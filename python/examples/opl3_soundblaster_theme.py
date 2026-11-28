"""Sixteen Colours - a Sound Blaster 16 (YMF262 / OPL3) theme.

The OPL3 has six channels that play 4-operator patches ('4-Op 1..6') and six 2-operator channels ('FM 7..12'):
  * 4-Op 1 lead, 4-Op 3 bass,
  * 4-Op 2 / 4-Op 4 / 4-Op 5 play one chord note each (song.spread): electric piano, then strings,
  * 4-Op 6 a bell counter line, FM 7 a 2-operator echo of the lead, FM 9 a plucked arpeggio,
  * FM 8 an own patch that uses the OPL3-only waveforms (square + logarithmic sawtooth),
  * FM 11 kick / snare / toms, FM 12 hats.

Key: C major (C G Am F / F G Em Am).  120 bpm, 20 bars.
"""
from chiptune import Song

song = Song("opl3", name="Sixteen Colours", bpm=120, key="C major")
lead, bass, bell, arp, buzz = song["4-Op 1"], song["4-Op 3"], song["4-Op 6"], song["FM 9"], song["FM 8"]
KEYS = ["4-Op 2", "4-Op 4", "4-Op 5"]
lead.instrument = "4-Op Lead"
bass.instrument = "4-Op Bass"
bell.instrument = "4-Op Bell"
arp.instrument = "Pluck"
song["FM 7"].instrument = "Square Lead"

# an own 2-operator patch: additive (algorithm 1), square wave + log sawtooth, the chip's vibrato on the second operator
song.new_instrument("Buzz Pad", kind="opl2", fm=dict(algorithm=1, feedback=2, operators=[
    dict(multiple=1, level=16, attack_ms=200, decay_ms=800, sustain=0.8, release_ms=400, wave=6, tremolo=True),
    dict(multiple=2, level=20, attack_ms=250, decay_ms=800, sustain=0.8, release_ms=500, wave=7, vibrato=True)]))
buzz.instrument = "Buzz Pad"
song.mix(**{"4-Op 1": 1.0, "4-Op 2": 0.7, "4-Op 4": 0.7, "4-Op 5": 0.7, "4-Op 3": 1.0, "4-Op 6": 0.5,
            "FM 7": 0.4, "FM 8": 0.45, "FM 9": 0.5, "FM 11": 1.0, "FM 12": 0.7})

A_CHORDS = "C G Am F"
B_CHORDS = "F G Em Am"

A_LEAD = """
    E5:4 G5:4 C6:6 B5:2 | D6:4 B5:4 G5:8 | C6:3 B5:3 A5:2 E5:4 A5:4 | A5:4 C6:4 F5:8 |
    E5:2 G5:2 C6:4 E6:6 D6:2 | D6:4 B5:2 G5:2 D6:8 | C6:4 A5:4 E6:4 C6:4 | A5:4 C6:4 F6:8 |
"""
B_LEAD = """
    A5:6 C6:2 F6:4 C6:4 | B5:6 D6:2 G6:4 D6:4 | G6:4 E6:4 B5:4 E6:4 | E6:6 C6:2 A5:8 |
    F6:2 A6:2 C7:4 A6:4 F6:4 | G6:6 B6:2 D7:4 B6:4 | B6:4 G6:4 E6:4 G6:4 | A6:8 E6:4 C6:4 |
"""
BELLS = "E6:16 | D6:16 | E6:16 | C6:16"


def bed(chords, repeat, instrument, rhythm=None, volume=10):
    """Three-note chords spread over the 4-op channels; bass, arpeggio and the buzz pad follow the chords."""
    comp = song.comp_pattern(chords, lo="G3", hi="G4", volume=volume) if rhythm is None else \
        song.comp_pattern(chords, rhythm=rhythm, lo="G3", hi="G4", volume=volume)
    for name in KEYS:
        song[name].instrument = instrument
    song.spread(comp.repeat(repeat), KEYS, at=0)
    bass.bass(chords, style="octave", repeat=repeat, volume=14)
    arp.arp(chords, pattern="updown", rate=2, octave=4, length=2, volume=9, repeat=repeat)
    buzz.bass(chords, style="root", octave=3, repeat=repeat, volume=8)        # sustained roots


@song.section("intro", bars=4)
def intro(sec):
    bed(A_CHORDS, 1, "4-Op Strings")
    bell.seq(BELLS, volume=10)
    sec.drums(hat="x.x.x.x.x.x.x.x.", bars=2, at=sec.bar(2))
    sec.kit.roll("snare", length=8, at=sec.bar(3, 2))


@song.section("a", bars=8)
def part_a(sec):
    bed(A_CHORDS, 2, "4-Op E.Piano", rhythm="x--x--x-x--x--x-", volume=11)
    lead.seq(A_LEAD, volume=13)
    song["FM 7"].echo_of(lead, delay=3, volume=0.5, start=0, end=sec.length)
    sec.drums(kick="x.....x.x.......", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=7)
    sec.drums(kick="x.....x.x.......", snare="....x.....x.x.xX", hat="x.x.x.x.x.......")


@song.section("b", bars=8)
def part_b(sec):
    bed(B_CHORDS, 2, "4-Op Strings")
    lead.seq(B_LEAD, volume=14, instrument="4-Op Brass")
    bell.seq(BELLS, repeat=2, volume=10, transpose=5)
    song["FM 7"].echo_of(lead, delay=3, volume=0.5, start=0, end=sec.length)
    sec.kit.hit("crash", at=0)
    sec.drums(kick="x...x...x.x.x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", open_hat="..............x.", bars=7)
    sec.drums(kick="x...x...x.......", snare="....x...x.x.xxXX", hat="x.x.x.x.........",
              tom_hi="..........x.....", tom_low="...........x....")


song.arrange("intro a b")

print(song.kit.describe())
print(song.summary())
song.load()
