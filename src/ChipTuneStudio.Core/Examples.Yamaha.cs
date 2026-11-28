namespace ChipTuneStudio.Core;

// Example tracks of the Yamaha FM consoles (AdLib, Sound Blaster 16, X68000).
public static partial class ExampleSongs
{
    static string Arp(string a, string b, string c) => $"-:2 {a}:2 -:2 {b}:2 - {c}:2 - {b}:2 -:2 ";
    static string Pump(string lo, string hi) => $"{lo} {lo} {hi} {lo} {lo} {hi} {lo} {hi} {lo} {lo} {hi} {lo} {lo} {hi} {lo} {hi} ";

    // ------------------------------------------------------------------ AdLib: DOS-game title theme in D minor

    static Song AdLib()
    {
        var b = new B("adlib", "Turbo Button", 130, 8, "k=Kick,s=Snare,t=Tom,h=Hat,c=Crash");
        const string lead =
            "D5:3 F5:3 A5:2 G5:3 F5:3 D5:2 | Bb4:2 D5:2 F5:2 Bb5:2 A5:4 F5:4 | E5:3 G5:3 C6:2 Bb5:3 G5:3 E5:2 | D5:4 A5:4 D6:8 | " +
            "F5:3 A5:3 D6:2 C6:3 A5:3 F5:2 | D6:2 Bb5:2 F5:2 Bb5:2 D6:2 F6:2 D6:2 Bb5:2 | E6:2 C6:2 G5:2 C6:2 E6:4 G6:4 | E6:4 C#6:4 A5:8";
        b.Ch(0, "Lead");
        b.Seq(0, 0, lead);

        string dm = Arp("F4", "A4", "D5"), bb = Arp("F4", "Bb4", "D5"), c = Arp("E4", "G4", "C5"), a = Arp("E4", "A4", "C#5");
        b.Ch(1, "E.Piano");
        b.Seq(1, 0, dm + bb + c + dm + dm + bb + c + a, 0, 11);

        b.Ch(2, "Synth Bass");
        b.Seq(2, 0, Pump("D2", "D3") + Pump("Bb1", "Bb2") + Pump("C2", "C3") + Pump("D2", "D3") +
                    Pump("D2", "D3") + Pump("Bb1", "Bb2") + Pump("C2", "C3") + Pump("A1", "A2"), 0, 14);

        b.Ch(3, "Strings", 0.8);
        b.Seq(3, 0, "F4:16 F4:16 E4:16 F4:16 F4:16 F4:16 E4:16 E4:16", 0, 9);
        b.Ch(4, "Strings", 0.8);
        b.Seq(4, 0, "A4:16 Bb4:16 G4:16 A4:16 A4:16 Bb4:16 G4:16 C#5:16", 0, 9);

        b.Ch(5, "Bell");
        b.Seq(5, 3, lead, 0, 5);                                    // quiet echo of the lead
        b.Ch(6, "Organ", 0.7);
        b.Seq(6, 0, "D4:16 D4:16 C4:16 D4:16 D4:16 D4:16 C4:16 A3:16", 0, 7);

        b.Drums(7, 0, 14, Times(7, "k...s...k.k.s...").Append("k...s...k.t.s.tt").ToArray());
        b.Drums(8, 0, 12, Times(7, "h.h.h.h.h.h.h.h.").Prepend("c.h.h.h.h.h.h.h.").ToArray());
        return b.Song;
    }

    // ------------------------------------------------------------------ Sound Blaster 16: bright 4-operator theme in C major

    static Song Opl3()
    {
        var b = new B("opl3", "Sixteen Bit Sunrise", 118, 8, "k=Kick,s=Snare,t=Tom,h=Hat,c=Crash");
        const string lead =
            "E5:4 G5:4 C6:6 B5:2 | D6:4 B5:4 G5:8 | C6:3 B5:3 A5:2 E5:4 A5:4 | A5:4 C6:4 F5:8 | " +
            "E5:2 G5:2 C6:4 E6:6 D6:2 | D6:4 B5:2 G5:2 D6:8 | C6:4 A5:4 F5:4 A5:4 | B5:4 D6:4 G6:8";
        b.Ch(0, "4-Op Lead");
        b.Seq(0, 0, lead);

        string c = Arp("E4", "G4", "C5"), g = Arp("D4", "G4", "B4"), am = Arp("E4", "A4", "C5"), f = Arp("F4", "A4", "C5");
        b.Ch(1, "4-Op E.Piano");
        b.Seq(1, 0, c + g + am + f + c + g + f + g, 0, 11);

        b.Ch(2, "4-Op Bass");
        b.Seq(2, 0, Pump("C2", "C3") + Pump("G1", "G2") + Pump("A1", "A2") + Pump("F1", "F2") +
                    Pump("C2", "C3") + Pump("G1", "G2") + Pump("F1", "F2") + Pump("G1", "G2"), 0, 14);

        b.Ch(3, "4-Op Strings", 0.8);
        b.Seq(3, 0, "G4:16 G4:16 A4:16 A4:16 G4:16 G4:16 A4:16 B4:16", 0, 9);
        b.Ch(4, "4-Op Strings", 0.8);
        b.Seq(4, 0, "C5:16 B4:16 C5:16 C5:16 C5:16 D5:16 C5:16 D5:16", 0, 9);
        b.Ch(5, "4-Op Bell");
        b.Seq(5, 0, "E6:16 D6:16 E6:16 F6:16 E6:16 D6:16 C6:16 D6:16", 0, 7);

        b.Ch(6, "Pluck");
        b.Seq(6, 3, lead, 0, 8);                                    // 2-operator echo of the lead, on the other side
        b.Ch(7, "Camel Pad", 0.7);
        b.Seq(7, 0, "E4:16 D4:16 E4:16 F4:16 E4:16 D4:16 F4:16 G4:16", 0, 7);

        b.Drums(10, 0, 14, Times(3, "k.....k.s.......").Append("k.....k.s...t.t.").Concat(Times(3, "k...s...k.k.s...")).Append("k...s...k.t.s.tt").ToArray());
        b.Drums(11, 0, 12, Times(7, "h.h.h.h.h.h.h.h.").Prepend("c.h.h.h.h.h.h.h.").ToArray());
        return b.Song;
    }

    // ------------------------------------------------------------------ X68000: fast arcade tune in E minor

    static Song X68000()
    {
        var b = new B("x68000", "Neon Arcade Run", 150, 8, "k=ADPCM Kick,s=ADPCM Snare,t=ADPCM Tom,c=ADPCM Crash,h=FM Noise Hat");
        const string lead =
            "B5:2 E6:2 G6:2 E6:2 B5:4 G5:4 | C6:2 E6:2 G6:2 E6:2 C6:4 E6:4 | D6:3 F#6:3 A6:2 F#6:4 D6:4 | E6:6 D6:2 B5:8 | " +
            "G6:2 F#6:2 E6:2 D6:2 E6:4 B5:4 | C6:3 E6:3 G6:2 A6:4 G6:4 | F#6:2 D6:2 A5:2 D6:2 F#6:2 A6:2 F#6:2 D6:2 | B5:4 D#6:4 F#6:8";
        b.Ch(0, "FM Saw Lead");
        b.Seq(0, 0, lead);

        string em = Arp("E4", "G4", "B4"), c = Arp("E4", "G4", "C5"), d = Arp("D4", "F#4", "A4"), bm = Arp("D#4", "F#4", "B4");
        b.Ch(1, "FM E.Piano");
        b.Seq(1, 0, em + c + d + em + em + c + d + bm, 0, 11);

        b.Ch(2, "FM Bass");
        b.Seq(2, 0, Pump("E2", "E3") + Pump("C2", "C3") + Pump("D2", "D3") + Pump("E2", "E3") +
                    Pump("E2", "E3") + Pump("C2", "C3") + Pump("D2", "D3") + Pump("B1", "B2"), 0, 14);

        b.Ch(3, "FM Strings", 0.8);
        b.Seq(3, 0, "G4:16 G4:16 F#4:16 G4:16 G4:16 G4:16 F#4:16 F#4:16", 0, 9);
        b.Ch(4, "FM Strings", 0.8);
        b.Seq(4, 0, "B4:16 C5:16 A4:16 B4:16 B4:16 C5:16 A4:16 B4:16", 0, 9);

        const string stab = ":2 -:6 ";
        b.Ch(5, "FM Brass", 0.8);
        b.Seq(5, 0, string.Concat(new[] { "B4", "G4", "A4", "B4", "B4", "G4", "A4", "F#4" }.Select(n => n + stab + n + stab)), 0, 10);
        b.Ch(6, "FM Bell");
        b.Seq(6, 3, lead, 0, 5);                                    // quiet echo of the lead

        b.Drums(7, 0, 12, Times(8, "h.h.h.h.h.h.h.h."));           // the chip's noise generator (FM 8)
        b.Drums(8, 0, 14, Times(7, "k...s...k.k.s...").Prepend("c...s...k.k.s...").Take(7).Append("k...s...k.t.s.tt").ToArray());
        return b.Song;
    }
}
