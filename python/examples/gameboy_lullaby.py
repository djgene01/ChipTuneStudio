"""Paper Moon Lullaby - a gentle Game Boy waltz in 3/4.

Shows: beats_per_bar=3, a custom soft lead instrument, a voice-led broken-chord accompaniment on
Pulse 2, a wave-channel bass with slash chords, very quiet noise "brushes", an A A B A form.

Key: F major.  92 bpm, 32 bars of 12 steps.
"""
from chiptune import Song

song = Song("gb", name="Paper Moon Lullaby", bpm=92, beats_per_bar=3, key="F major")
lead, harp, wave = song["Pulse 1"], song["Pulse 2"], song["Wave"]

song.new_instrument("Lullaby", base="Lead", duty=2, attack_ms=25, decay_ms=450, sustain=0.55, release_ms=220,
                    vibrato_depth=0.2, vibrato_rate=5, vibrato_delay_ms=320)
lead.instrument = "Lullaby"
harp.instrument = "Pluck"
wave.instrument = "Wave Bass"
song.mix(pulse_1=0.85, pulse_2=0.55, wave=0.8, noise=0.35)
lead.pan, harp.pan = -0.15, 0.3                              # the Game Boy is stereo

A_CHORDS = "F Dm Bb C F Dm Gm:6 C:6 F"                       # one bar each; Gm and C share a bar
B_CHORDS = "Bb F/A Gm C Bb F/A Gm:6 C:6 F"

A_LEAD = """
    A4:8 C5:4 | F5:8 D5:4 | D5:4 F5:4 Bb5:4 | G5:8 E5:4 |
    A4:8 C5:4 | F5:8 A5:4 | Bb5:4 A5:2 G5:4 E5:2 | F5:12 |
"""
B_LEAD = """
    D5:4 F5:4 D5:4 | C5:8 A4:4 | Bb4:4 D5:4 G5:4 | E5:8 C5:4 |
    D5:4 F5:4 Bb5:4 | A5:8 F5:4 | G5:4 Bb5:2 A5:4 G5:2 | F5:12 |
"""


def accompany(sec, chords):
    # broken chords: low-mid-high-mid-high-mid, voice-led so the figure stays in one register
    harp.arp(chords, pattern=[0, 1, 2, 1, 2, 1], rate=2, voicing="lead", lo="C4", hi="G5", volume=9)
    wave.bass(chords, style="root", octave=2, gate=0.9)
    sec.drums(hat="....o...o...", bars=sec.bars, volume=10)        # brushes on beats 2 and 3


@song.section("a", bars=8)
def part_a(sec):
    accompany(sec, A_CHORDS)
    lead.seq(A_LEAD, volume=(12, 13, 11)[sec.index])        # each reprise has its own dynamic
    if sec.index == 2:                                       # last time: let the melody fade away
        lead.fade(11, 7, sec.bar(6), sec.bar(8))


@song.section("b", bars=8)
def part_b(sec):
    accompany(sec, B_CHORDS)
    lead.seq(B_LEAD, volume=13)


song.arrange("a a b a")

print(song.summary())
print(harp.ascii(bars=4))
song.load()
