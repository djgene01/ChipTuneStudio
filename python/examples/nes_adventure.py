"""Overworld Dawn - an authentic NES (Ricoh 2A03) arrangement.

Five monophonic channels, so the classic tricks do the work:
  * Pulse 2 plays whole chords with fast-arpeggio instruments (mono="arp"),
  * in the B section Pulse 2 becomes an echo of the lead (delayed, quieter copy),
  * the triangle is the bass (it has no volume control), DPCM plays kick/snare/toms, noise the hats.

Key: C major (B section leans on A minor).  150 bpm, 26 bars.
"""
from chiptune import Song

song = Song("nes", name="Overworld Dawn", bpm=150, key="C major")
pulse1, pulse2, triangle = song["Pulse 1"], song["Pulse 2"], song["Triangle"]

# a lead with a little duty-cycle "blip" at the note start and delayed vibrato
song.new_instrument("Hero Lead", base="Lead", duty_seq=[1, 1, 2], decay_ms=220, sustain=0.7,
                    vibrato_depth=0.3, vibrato_rate=6, vibrato_delay_ms=180)
pulse1.instrument = "Hero Lead"
pulse2.instrument = "Pluck"
pulse2.mono = "arp"                     # chords on this mono channel become arpeggio instruments
song.mix(pulse_1=0.9, pulse_2=0.7, triangle=1.0, noise=0.7, dpcm=0.9)

A_CHORDS = "C G Am Em F C Dm G"
B_CHORDS = "Am F C G Am F G G"

A_LEAD = """
    E5:4 G5:4 C6:6 B5:2 | D6:6 B5:2 G5:8      | C6:4 A5:4 E5:4 A5:4 | G5:6 E5:2 B4:8 |
    A5:4 C6:4 F5:4 A5:4 | G5:6 E5:2 C5:4 E5:4 | F5:4 A5:4 D6:6 C6:2 | B5:8 D6:4 G5:4 |
"""
B_LEAD = """
    A4:2 C5:2 E5:4 A5:4 G5:2 E5:2 | F5:6 A5:2 C6:4 A5:4 | G5:2 E5:2 C5:4 E5:4 G5:4 | D5:6 G5:2 B5:8 |
    A4:2 C5:2 E5:4 A5:4 C6:2 A5:2 | C6:6 A5:2 F5:4 A5:4 | B5:4 D6:4 G5:4 B5:4      | G5:2 A5:2 B5:2 C6:2 D6:8 |
"""


@song.section("intro", bars=2)
def intro(sec):
    pulse2.comp("C G", rhythm="x--x--x-x--x--x-", volume=10)
    triangle.bass("C G", style="root", rhythm="x-------x-----x-")
    sec.drums(hat="x...x...x...x...")
    sec.drums(hat="x...x...........", tom_hi="........xx......", tom_mid="..........xx....", tom_low="............xxxX")


@song.section("a", bars=8)
def part_a(sec):
    reprise = sec.index == 1                                 # second time this section plays
    pulse1.seq(A_LEAD, volume=14 if reprise else 13)
    pulse2.comp(A_CHORDS, rhythm="x--x--x-x--x--x-", volume=9)
    triangle.bass(A_CHORDS, style="octave")
    hats = "x.xxx.xxx.xxx.xx" if reprise else "x.x.x.x.x.x.x.x."
    sec.drums(kick="x.....x.x.......", snare="....x.......x...", hat=hats, bars=7)
    sec.drums(kick="x.....x.x.......", snare="....x.......x.xX", hat="x.x.x.x.x.x.x...")


@song.section("b", bars=8)
def part_b(sec):
    pulse1.seq(B_LEAD, volume=13)
    pulse1.fade(11, 15, sec.bar(7), sec.bar(8))              # crescendo on the final run-up
    # the echo trick: Pulse 2 repeats the lead 3 steps later at 45% volume
    pulse2.echo_of(pulse1, delay=3, volume=0.45, start=0, end=sec.length, instrument="Lead 25%")
    triangle.bass(B_CHORDS, style="fifth", rhythm="x--x--x-x--x--x-")
    sec.drums(kick="x...x...x...x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.",
              open_hat="..............x.", bars=7)
    sec.drums(kick="x...x...........", snare="....x...........", hat="x.x.x.x.........",
              tom_hi="........xx......", tom_mid="..........xx....", tom_low="............xxxX")


song.arrange("intro a b a")

print(song.kit.describe())
print(song.summary())
print(pulse2.ascii(bars=2, start_bar=2))
song.load()
