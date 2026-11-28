"""Paper Boats - your own WAV samples on the Chip Studio console.

The script first MAKES three small WAV files (a plucked string, a breathy looped tone and a thump) so that it
runs anywhere; replace those paths with your own recordings.  song.sample(name, path, root=...) embeds the
audio in the project, so the saved song needs no external files.

A minor, 96 BPM.  Form: intro - verse - chorus - verse - chorus - outro.
"""
import math
import os
import random
import tempfile

from chiptune import Song, write_wav

RATE = 22050
folder = tempfile.mkdtemp(prefix="chiptune-samples-")


def pluck(hz, seconds=1.4):
    """Karplus-Strong plucked string."""
    rnd = random.Random(7)
    n = int(RATE / hz)
    line = [rnd.uniform(-1, 1) for _ in range(n)]
    out = []
    for i in range(int(RATE * seconds)):
        v = line[i % n]
        line[i % n] = 0.497 * (v + line[(i + 1) % n])
        out.append(v)
    return out


def breath(hz, seconds=0.5):
    """A soft tone with a little noise; a whole number of cycles, so it loops cleanly."""
    rnd = random.Random(3)
    cycles = round(hz * seconds)
    n = round(cycles * RATE / hz)
    return [0.6 * math.sin(2 * math.pi * cycles * i / n) + 0.25 * math.sin(4 * math.pi * cycles * i / n)
            + 0.04 * rnd.uniform(-1, 1) for i in range(n)]


def thump(seconds=0.35):
    out, phase = [], 0.0
    for i in range(int(RATE * seconds)):
        t = i / RATE
        phase += (48 + 170 * math.exp(-t * 38)) / RATE
        out.append(math.sin(2 * math.pi * phase) * math.exp(-t * 9))
    return out


write_wav(os.path.join(folder, "string-A2.wav"), pluck(110.0), RATE)
write_wav(os.path.join(folder, "breath-A3.wav"), breath(220.0), RATE)
write_wav(os.path.join(folder, "thump.wav"), thump(), RATE)

song = Song("studio", name="Paper Boats", bpm=96, key="A minor", loop=False)

string = song.sample("Plucked String", os.path.join(folder, "string-A2.wav"), root="A2", release_ms=400)
breathy = song.sample("Breath Pad", os.path.join(folder, "breath-A3.wav"), root="A3", loop=True,
                      attack_ms=180, release_ms=500, filter=dict(type="lowpass", cutoff_hz=2600, resonance=0.1))
song.sample("Thump", os.path.join(folder, "thump.wav"), drum=True)
song.kit.map("kick", instrument="Thump")

song.keys.instrument = string
song.arp.instrument = string
song.bass.instrument = string
song.pad.instrument = breathy
song.lead.instrument = "Soft Lead"

song.mix(lead=0.9, keys=1.2, arp=0.9, pad=0.8, bass=1.5, drums=1.3, drums_2=1.0)
song.effects.preset("synthwave")
song.keys.send(reverb=0.3)
song.arp.send(reverb=0.25, delay=0.35)
song.pad.send(reverb=0.4, chorus=0.4)
song.lead.send(reverb=0.3, delay=0.25)

VERSE = "Am F C G"
CHORUS = "F G Am Am F G C E"
TUNE = song.pattern("""
    A4:6 C5:2 E5:4 D5:4 | C5:6 A4:2 G4:8 | A4:4 C5:4 F5:4 E5:4 | D5:8 B4:4 G4:4 |
    A4:6 C5:2 E5:4 G5:4 | F5:6 D5:2 B4:8 | C5:4 E5:4 G5:4 E5:4 | E5:12 R:4""")


@song.section("intro", bars=4)
def intro(sec):
    sec.pad.comp(VERSE, volume=9)
    sec.arp.arp(VERSE, pattern="updown", rate=2, octave=4, length=4, volume=10)


@song.section("verse", bars=8)
def verse(sec):
    sec.pad.comp(VERSE, repeat=2, volume=9)
    sec.keys.comp(VERSE, rhythm="x..x..x.x..x..x.", repeat=2, volume=11, velocity=90)
    sec.arp.arp(VERSE, pattern=[0, 2, 1, 2], rate=2, octave=4, length=4, volume=9, repeat=2)
    sec.bass.bass(VERSE, style="root", rhythm="x.....x.x.......", repeat=2, volume=13)
    sec.drums(kick="x.....x...x.....", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=8)


@song.section("chorus", bars=8)
def chorus(sec):
    sec.kit.hit("crash", at=0)
    sec.pad.comp(CHORUS, volume=10)
    sec.keys.comp(CHORUS, rhythm="x..x..x.x..x..x.", volume=12, velocity=104)
    sec.arp.arp(CHORUS, pattern="up", rate=2, octave=4, octaves=2, length=4, volume=9)
    sec.bass.bass(CHORUS, style="fifth", rhythm="x..x..x.x..x..x.", volume=13)
    sec.lead.place(TUNE, at=0, volume=12)
    sec.drums(kick="x...x...x...x...", snare="....x.......x...", hat="x.xxx.xxx.xxx.xx", bars=7)
    sec.drums(kick="x...x...x.......", snare="....x...x.x.xxxx", hat="x.x.x.x.........")


@song.section("outro", bars=4)
def outro(sec):
    sec.pad.comp("F G Am Am", volume=9)
    sec.arp.arp("F G Am Am", pattern="down", rate=2, octave=4, length=6, volume=9)
    sec.bass.bass("F G Am Am", style="root", rhythm="x...............", volume=12)


song.arrange("intro verse chorus verse chorus outro")
song.fade_out("2bar")

print(song.summary())
song.load()                             # open it in the studio (no-op when run with plain python)
