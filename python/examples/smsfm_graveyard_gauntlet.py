"""Graveyard Gauntlet - a Sega Master System FM (YM2413 OPLL + SN76489 PSG) gothic arcade theme.

Inspired by classic late-80s haunted action-platformer soundtracks (Ghosts 'n Goblins style):
  * FM 1 cutting YM2413 FM Synth / FM Elec Guitar lead, FM 7 a Vibraphone chime echo,
  * FM 2 relentless baroque 16th-note FM Harpsichord arpeggios,
  * FM 3 galloping FM Synth Bass,
  * FM 4 / FM 5 haunted Violin & Pipe Organ harmony bed,
  * FM 6 dramatic FM Trumpet stabs,
  * FM 8 kick / snare / toms and FM 9 hats / crash (YM2413 rhythm percussion),
  * PSG 1 / PSG 2 / PSG 3 / PSG Noise layer classic SN76489 8-bit square sparkle and extra snare bite.

Key: D harmonic minor (Dm A Dm A / Dm Bb Gm A / Gm Dm Edim A / Bb C Gm A).  154 bpm, 20 bars.
"""
from chiptune import Song

song = Song("smsfm", name="Graveyard Gauntlet", bpm=154, key="D minor")
lead = song["FM 1"]
harp = song["FM 2"]
bass = song["FM 3"]
violin = song["FM 4"]
organ = song["FM 5"]
brass = song["FM 6"]
vibe = song["FM 7"]
psg_lead = song["PSG 1"]
psg_arp = song["PSG 2"]
psg_pulse = song["PSG 3"]
psg_noise = song["PSG Noise"]

lead.instrument = "FM Synth"
harp.instrument = "FM Harpsichord"
bass.instrument = "FM Synth Bass"
violin.instrument = "FM Violin"
organ.instrument = "FM Organ"
brass.instrument = "FM Trumpet"
vibe.instrument = "FM Vibraphone"
psg_lead.instrument = "PSG Lead"
psg_arp.instrument = "PSG Arp Minor"
psg_pulse.instrument = "PSG Pluck"
psg_noise.instrument = "Noise Snare"

song.mix(
    fm_1=0.92, fm_2=0.72, fm_3=0.95, fm_4=0.62, fm_5=0.56, fm_6=0.68, fm_7=0.50,
    fm_8=0.92, fm_9=0.78, psg_1=0.46, psg_2=0.40, psg_3=0.42, psg_noise=0.40,
)

INTRO_CHORDS = "Dm A Dm A"
A_CHORDS = "Dm A Dm A Dm Bb Gm A"
B_CHORDS = "Gm Dm Edim A Bb C Gm A"

LEAD_A = """
    D5:2 F5:2 A5:2 D6:2 C#6:2 D6:2 A5:2 F5:2 |
    E5:2 G5:2 Bb5:2 C#6:2 A5:4 G5:2 E5:2 |
    F5:2 A5:2 D6:2 F6:2 E6:2 D6:2 Bb5:2 G5:2 |
    A5:2 G5:2 F5:2 E5:2 C#5:2 E5:2 A5:2 C#6:2 |
    D6:3 C#6:1 D6:2 F6:2 E6:2 D6:2 A5:2 F5:2 |
    Bb5:2 D6:2 F6:2 D6:2 Bb5:2 A5:2 G5:2 F5:2 |
    G5:2 Bb5:2 D6:2 G6:2 E6:2 C#6:2 A5:2 E6:2 |
    D6:4 A5:2 F5:2 D5:4 A5:4 |
"""

LEAD_B = """
    G5:2 Bb5:2 D6:2 G6:4 F6:2 E6:2 D6:2 |
    A5:2 D6:2 F6:2 E6:2 D6:2 C#6:2 D6:2 A5:2 |
    E5:2 G5:2 Bb5:2 C#6:2 E6:2 G6:2 F6:2 E6:2 |
    A5:4 C#6:2 E6:2 A6:4 G6:2 E6:2 |
    F6:2 D6:2 Bb5:2 D6:2 F6:2 G6:2 F6:2 D6:2 |
    E6:2 C6:2 G5:2 C6:2 E6:2 F6:2 E6:2 C6:2 |
    D6:2 Bb5:2 G5:2 Bb5:2 C#6:2 Bb5:2 G5:2 E5:2 |
    A5:2 C#6:2 E6:2 A6:2 D6:4 -:4 |
"""


def gothic_bed(chords, repeat=1):
    """Baroque harpsichord arps, galloping FM bass, haunted violin/organ bed, and SN76489 pulse."""
    harp.arp(chords, pattern="updown", rate=1, octave=4, length=1, volume=11, repeat=repeat)
    bass.bass(chords, style="octave", repeat=repeat, volume=14)
    pad = song.comp_pattern(chords, lo="A3", hi="A4", volume=9)
    song.spread(pad.repeat(repeat), ["FM 4", "FM 5"], at=0)
    psg_pulse.bass(chords, style="octave", octave=3, repeat=repeat, volume=8)


@song.section("intro", bars=4)
def intro(sec):
    gothic_bed(INTRO_CHORDS)
    brass.seq("D5:2 -:6 A4:2 -:6 | C#5:2 -:6 A4:2 -:6 | D5:2 -:6 F5:2 -:6 | A5:4 C#6:4 E6:8", volume=11)
    vibe.seq("D6:8 -:8 C#6:8 -:8 D6:8 -:8 A5:8 -:8", volume=8)
    sec.drums(kick="x...x...x...x...", hat="x.x.x.x.x.x.x.x.", bars=3)
    sec.drums(kick="x...x...x.......", hat="x.x.x.x.........",
              tom_hi="..........x.....", tom_low="...........x....")
    sec.kit.roll("snare", length=4, at=sec.bar(3, 3))


@song.section("a", bars=8)
def part_a(sec):
    gothic_bed(A_CHORDS)
    lead.seq(LEAD_A, volume=14)
    vibe.echo_of(lead, delay=3, volume=0.45, start=0, end=sec.length)
    brass.seq(
        "D5:2 -:6 A4:2 -:6 | C#5:2 -:6 A4:2 -:6 | D5:2 -:6 G5:2 -:6 | A5:2 -:2 G5:2 -:2 E5:4 -:4 | "
        "D5:2 -:6 F5:2 -:6 | Bb4:2 -:6 D5:2 -:6 | G5:2 -:6 E5:2 -:6 | D5:4 A4:4 C#5:4 E5:4",
        volume=10,
    )
    psg_arp.arp(A_CHORDS, pattern="up", rate=4, octave=4, length=2, volume=8)
    sec.kit.hit("crash", at=0)
    sec.drums(kick="x...x...x.x.x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=7)
    sec.drums(kick="x.x.x...x.......", snare="....x.......xxxx", hat="x.x.x.x.x.......",
              tom_hi="........x.......", tom_low="..........x.....")
    psg_noise.seq(" ".join(["-:4 C5:1 -:7 C5:1 -:3"] * 8), volume=8)


@song.section("b", bars=8)
def part_b(sec):
    gothic_bed(B_CHORDS)
    lead.seq(LEAD_B, volume=14, instrument="FM Elec Guitar")
    psg_lead.seq(LEAD_B, volume=9)
    vibe.echo_of(lead, delay=3, volume=0.45, start=0, end=sec.length)
    brass.seq(
        "G5:2 -:2 Bb5:2 -:2 D6:4 -:4 | A5:2 -:2 F5:2 -:2 D5:4 -:4 | "
        "Bb5:2 -:2 G5:2 -:2 E5:4 -:4 | A5:2 -:2 C#6:2 -:2 E6:4 -:4 | "
        "F5:2 -:2 Bb5:2 -:2 D6:4 -:4 | E5:2 -:2 G5:2 -:2 C6:4 -:4 | "
        "D6:2 -:2 Bb5:2 -:2 C#6:2 -:2 G5:2 -:2 | A5:4 C#6:4 D6:4 -:4",
        volume=11,
    )
    psg_arp.arp(B_CHORDS, pattern="updown", rate=2, octave=4, length=2, volume=8)
    sec.kit.hit("crash", at=0)
    sec.kit.hit("crash", at=sec.bar(4))
    sec.drums(kick="x...x...x.x.x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=7)
    sec.drums(kick="x.x.x...x.......", snare="....x...x...xxxx", hat="x.x.x.x.........",
              tom_hi="......x.........", tom_low="..........x.....")
    psg_noise.seq(" ".join(["-:4 C5:1 -:7 C5:1 -:3"] * 8), volume=9)


song.arrange("intro a b")

print(song.kit.describe())
print(song.summary())
song.load()
