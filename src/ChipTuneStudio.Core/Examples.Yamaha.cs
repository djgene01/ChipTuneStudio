namespace ChipTuneStudio.Core;

// Example tracks of the Yamaha FM consoles (Sega Master System FM, AdLib, Sound Blaster 16, X68000).
public static partial class ExampleSongs
{
    static string Arp(string a, string b, string c) => $"-:2 {a}:2 -:2 {b}:2 - {c}:2 - {b}:2 -:2 ";
    static string Pump(string lo, string hi) => $"{lo} {lo} {hi} {lo} {lo} {hi} {lo} {hi} {lo} {lo} {hi} {lo} {lo} {hi} {lo} {hi} ";

    // ------------------------------------------------------------------ Sega Master System FM: gothic arcade graveyard anthem in D harmonic minor

    static Song MasterSystemFm()
    {
        var b = new B("smsfm", "Graveyard Gauntlet", 154, 16, "k=FM Kick,s=FM Snare,t=FM Tom,h=FM Hat,o=FM Open Hat,c=FM Crash,S=Noise Snare,H=Noise Hat");

        // FM 1: Cutting gothic arcade lead (A - A' - B - C, 16 bars)
        const string leadA =
            "D5:2 F5:2 A5:2 D6:2 C#6:2 D6:2 A5:2 F5:2 | " +
            "E5:2 G5:2 Bb5:2 C#6:2 A5:4 G5:2 E5:2 | " +
            "F5:2 A5:2 D6:2 F6:2 E6:2 D6:2 Bb5:2 G5:2 | " +
            "A5:2 G5:2 F5:2 E5:2 C#5:2 E5:2 A5:2 C#6:2 | ";
        const string leadA2 =
            "D6:3 C#6:1 D6:2 F6:2 E6:2 D6:2 A5:2 F5:2 | " +
            "Bb5:2 D6:2 F6:2 D6:2 Bb5:2 A5:2 G5:2 F5:2 | " +
            "G5:2 Bb5:2 D6:2 G6:2 E6:2 C#6:2 A5:2 E6:2 | " +
            "D6:4 A5:2 F5:2 D5:4 A5:4 | ";
        const string leadB =
            "G5:2 Bb5:2 D6:2 G6:4 F6:2 E6:2 D6:2 | " +
            "A5:2 D6:2 F6:2 E6:2 D6:2 C#6:2 D6:2 A5:2 | " +
            "E5:2 G5:2 Bb5:2 C#6:2 E6:2 G6:2 F6:2 E6:2 | " +
            "A5:4 C#6:2 E6:2 A6:4 G6:2 E6:2 | ";
        const string leadC =
            "F6:2 D6:2 Bb5:2 D6:2 F6:2 G6:2 F6:2 D6:2 | " +
            "E6:2 C6:2 G5:2 C6:2 E6:2 F6:2 E6:2 C6:2 | " +
            "D6:2 Bb5:2 G5:2 Bb5:2 C#6:2 Bb5:2 G5:2 E5:2 | " +
            "A5:2 C#6:2 E6:2 A6:2 D6:4 -:4";
        b.Ch(0, "FM Synth", 0.92);
        b.Seq(0, 0, leadA + leadA2 + leadB + leadC, 0, 14);

        // FM 2: Relentless baroque 16th-note gothic harpsichord arpeggios
        static string Harp(string a, string b2, string c, string d) => $"{a} {b2} {c} {d} {c} {b2} {a} {b2} {c} {d} {c} {b2} {a} {c} {d} {b2} ";
        string hDm = Harp("D4", "F4", "A4", "D5");
        string hA7 = Harp("C#4", "E4", "G4", "A4");
        string hGm = Harp("G4", "Bb4", "D5", "G5");
        string hBb = Harp("D4", "F4", "Bb4", "D5");
        string hC  = Harp("C4", "E4", "G4", "C5");
        string hEd = Harp("E4", "G4", "Bb4", "C#5");
        b.Ch(1, "FM Harpsichord", 0.72);
        b.Seq(1, 0,
            hDm + hA7 + hDm + hA7 +
            hDm + hBb + hGm + hDm +
            hGm + hDm + hEd + hA7 +
            hBb + hC  + hGm + hA7, 0, 11);

        // FM 3: Galloping arcade FM synth bass
        b.Ch(2, "FM Synth Bass", 0.95);
        b.Seq(2, 0,
            Pump("D2", "D3") + Pump("C#2", "C#3") + Pump("D2", "D3") + Pump("A1", "A2") +
            Pump("D2", "D3") + Pump("Bb1", "Bb2") + Pump("G1", "G2") + "D2 D2 D3 D2 D2 D3 F2 G2 A1 A1 A2 A1 C#2 E2 A2 G2 " +
            Pump("G1", "G2") + Pump("D2", "D3") + Pump("E2", "E3") + Pump("A1", "A2") +
            Pump("Bb1", "Bb2") + Pump("C2", "C3") + "G1 G1 G2 G1 Bb1 D2 G2 F2 E2 E2 G2 E2 Bb1 C#2 E2 G2 " +
            "A1 A1 A2 A1 C#2 E2 A2 G2 D2:4 A1:2 C#2:2 D2:4 -:4", 0, 14);

        // FM 4 & FM 5: Haunted gothic Violin & Pipe Organ harmony bed
        b.Ch(3, "FM Violin", 0.62);
        b.Seq(3, 0,
            "F4:16 E4:16 F4:8 Bb4:8 E4:16 " +
            "F4:16 F4:16 Bb4:8 E4:8 F4:8 E4:8 " +
            "Bb4:16 A4:16 Bb4:16 C#5:16 " +
            "D5:16 E5:16 D5:8 Bb4:8 C#5:8 D5:8", 0, 10);
        b.Ch(4, "FM Organ", 0.56);
        b.Seq(4, 0,
            "A4:16 G4:16 A4:8 D5:8 C#5:16 " +
            "A4:16 Bb4:16 D5:8 C#5:8 A4:8 G4:8 " +
            "D5:16 D5:16 C#5:16 E5:16 " +
            "F5:16 G5:16 G5:8 E5:8 E5:8 F5:8", 0, 9);

        // FM 6: Dramatic gothic Trumpet stabs on phrase hits
        b.Ch(5, "FM Trumpet", 0.68);
        b.Seq(5, 0,
            "D5:2 -:6 A4:2 -:6 | C#5:2 -:6 A4:2 -:6 | D5:2 -:6 G5:2 -:6 | A5:2 -:2 G5:2 -:2 E5:4 -:4 | " +
            "D5:2 -:6 F5:2 -:6 | Bb4:2 -:6 D5:2 -:6 | G5:2 -:6 E5:2 -:6 | D5:4 A4:4 C#5:4 E5:4 | " +
            "G5:2 -:2 Bb5:2 -:2 D6:4 -:4 | A5:2 -:2 F5:2 -:2 D5:4 -:4 | Bb5:2 -:2 G5:2 -:2 E5:4 -:4 | A5:2 -:2 C#6:2 -:2 E6:4 -:4 | " +
            "F5:2 -:2 Bb5:2 -:2 D6:4 -:4 | E5:2 -:2 G5:2 -:2 C6:4 -:4 | D6:2 -:2 Bb5:2 -:2 C#6:2 -:2 G5:2 -:2 | A5:4 C#6:4 D6:4 -:4", 0, 10);

        // FM 7: Eerie Vibraphone graveyard chimes (quiet 3-step echo of lead in B & C)
        b.Ch(6, "FM Vibraphone", 0.52);
        b.Seq(6, 0, "D6:8 -:8 A5:8 -:8 D6:8 -:8 C#6:8 -:8 D6:8 -:8 Bb5:8 -:8 G5:8 -:8 A5:8 -:8", 0, 8);
        b.Seq(6, 128 + 3, leadB + leadC, 0, 6);

        // FM 8 & FM 9: Driving gothic arcade drums (Kick, Snare, Tom, Hat, Open Hat, Crash)
        b.Ch(7, "FM Kick", 0.92);
        b.Drums(7, 0, 14,
            "k...s...k.k.s...", "k...s...k.k.s.s.", "k...s...k.k.s...", "k...s...k.t.sttt",
            "k...s...k.k.s...", "k...s...k.k.s.s.", "k...s...k.k.s...", "k.k.s...t.t.ssss",
            "k...s...k.k.s...", "k...s...k.k.s.s.", "k...s...k.k.s...", "k...s.s.k.t.sttt",
            "k...s...k.k.s...", "k...s...k.k.s.s.", "k...s...k.k.s...", "k.k.s.t.s.ttstss");
        b.Ch(8, "FM Hat", 0.78);
        b.Drums(8, 0, 11,
            "c.h.h.h.h.h.o.h.", "h.h.h.h.h.h.o.h.", "h.h.h.h.h.h.o.h.", "h.h.h.h.h.h.h.h.",
            "c.h.h.h.h.h.o.h.", "h.h.h.h.h.h.o.h.", "h.h.h.h.h.h.o.h.", "h.h.h.h.h.h.h.h.",
            "c.h.h.h.h.h.o.h.", "h.h.h.h.h.h.o.h.", "h.h.h.h.h.h.o.h.", "h.h.h.h.h.h.o.h.",
            "c.h.h.h.h.h.o.h.", "h.h.h.h.h.h.o.h.", "h.h.h.h.h.h.o.h.", "c.h.h.h.c.h.h.h.");

        // PSG 1-3 + PSG Noise: Classic Master System SN76489 8-bit sparkle layered with the FM
        b.Ch(9, "PSG Lead", 0.48);
        b.Seq(9, 128, leadB, 0, 8);                                  // 8-bit square doubling on the Bridge
        b.Seq(9, 192, leadC, 0, 9);                                  // and full Climax

        const string arpStab = "C4:4 -:4 C4:4 -:4";
        b.Ch(10, "PSG Arp Minor", 0.42);
        b.Chain(10, 0, 8,
            p(arpStab, 2, "PSG Arp Minor"), p(arpStab, -3, "PSG Arp Major"), p(arpStab, 2, "PSG Arp Minor"), p(arpStab, -3, "PSG Arp Major"),
            p(arpStab, 2, "PSG Arp Minor"), p(arpStab, -2, "PSG Arp Major"), p(arpStab, 7, "PSG Arp Minor"), p(arpStab, 2, "PSG Arp Minor"),
            p(arpStab, 7, "PSG Arp Minor"), p(arpStab, 2, "PSG Arp Minor"), p(arpStab, 4, "PSG Arp Minor"), p(arpStab, -3, "PSG Arp Major"),
            p(arpStab, -2, "PSG Arp Major"), p(arpStab, 0, "PSG Arp Major"), p(arpStab, 7, "PSG Arp Minor"), p(arpStab, -3, "PSG Arp Major"));

        // PSG 3: Tight 8-bit octave pulse locking into the bass (kept >= A2 for authentic SN76489 range)
        const string psgPulse = "C3 - C4 - C3 - C4 - C3 - C4 - C3 - C4 - ";
        b.Ch(11, "PSG Pluck", 0.44);
        b.Chain(11, 0, 8,
            p(psgPulse, 2), p(psgPulse, 1), p(psgPulse, 2), p(psgPulse, -3),
            p(psgPulse, 2), p(psgPulse, -2), p(psgPulse, 7), p(psgPulse, 2),
            p(psgPulse, 7), p(psgPulse, 2), p(psgPulse, 4), p(psgPulse, -3),
            p(psgPulse, -2), p(psgPulse, 0), p(psgPulse, 7), p(psgPulse, -3));

        // PSG Noise: Extra crisp SN76489 backbeat snare layer
        b.Ch(12, "Noise Snare", 0.42);
        b.Drums(12, 0, 9, Times(15, "....S.......S...").Append("....S.....S.S.SS").ToArray());

        return b.Song;
    }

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
