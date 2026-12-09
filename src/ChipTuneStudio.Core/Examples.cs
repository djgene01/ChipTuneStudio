namespace ChipTuneStudio.Core;

/// <summary>One built-in example track per console, each arranged for that chip's channels and limits.</summary>
public static partial class ExampleSongs
{
    /// <summary>Id of the synth-feature showcase (studio console): see CreateShowcase().</summary>
    public const string ShowcaseId = "studio-synth";

    /// <summary>Every example id: the console ids plus the showcase.</summary>
    public static IReadOnlyList<string> Ids => Consoles.All.Select(c => c.Id).Append(ShowcaseId).ToList();

    /// <summary>Example by id: a console id (that console's example) or "studio-synth" (the showcase). null if unknown.</summary>
    public static Song? Create(string id)
    {
        if (string.Equals(id, ShowcaseId, StringComparison.OrdinalIgnoreCase)) return CreateShowcase();
        return Consoles.Find(id) is { } con ? Create(con) : null;
    }

    public static Song Create(ConsoleTemplate con)
    {
        switch (con.Id)
        {
            case "nes": return Nes();
            case "vrc6": return Vrc6();
            case "gb": return GameBoy();
            case "sms": return MasterSystem();
            case "smsfm": return MasterSystemFm();
            case "atari2600": return Atari();
            case "ay": return Ay();
            case "c64": return C64();
            case "pce": return PcEngine();
            case "genesis": return Genesis();
            case "snes": return Snes();
            case "amiga": return Amiga();
            case "adlib": return AdLib();
            case "opl3": return Opl3();
            case "x68000": return X68000();
            case "studio": return Studio();
            default:
                var s = con.CreateSong(con.Name + " demo");
                DemoSong.Fill(s, con);
                return s;
        }
    }

    // ------------------------------------------------------------------ tiny arranging helper

    readonly record struct P(string Pat, int Tr = 0, string? Ins = null);
    static P p(string pat, int tr = 0, string? ins = null) => new(pat, tr, ins);

    sealed class B
    {
        public readonly Song Song;
        readonly Dictionary<char, Instrument> _drums = new();
        readonly ConsoleTemplate _con;

        /// <param name="drums">Drum letters, e.g. "k=Noise Kick,s=Noise Snare,h=Noise Hat".</param>
        public B(string console, string name, double bpm, int bars, string drums = "")
        {
            _con = Consoles.Get(console);
            Song = _con.CreateSong(name);
            Song.Bpm = bpm;
            Song.StepsPerBeat = 4;
            Song.LengthSteps = bars * 16;
            Song.Loop = true;
            foreach (var d in drums.Split(',', StringSplitOptions.RemoveEmptyEntries))
                _drums[d[0]] = Ins(d[2..]);
        }

        Instrument Ins(string name) => Song.FindInstrument(name) ?? throw new InvalidOperationException($"No instrument '{name}' in {Song.ConsoleId}");

        public void Ch(int ch, string? ins = null, double? vol = null, double? pan = null)
        {
            var c = Song.Channels[ch];
            if (ins != null) c.Instrument = Ins(ins).Id;
            if (vol != null) c.Volume = vol.Value;
            if (pan != null) c.Pan = pan.Value;
        }

        /// <summary>
        /// Places a sequence of tokens: NOTE[:LEN] (C4, F#5:2, Bb3:4), "-[:LEN]" for a rest, "*k[:LEN]" for a drum letter.
        /// Polyphonic channels also take chords "C4+E4+G4:4" and NOTE:ADVANCE:LENGTH (the note rings for LENGTH steps while
        /// the sequence only moves on by ADVANCE, so notes overlap).
        /// Notes are transposed by <paramref name="tr"/> semitones (drums are not). Returns the step after the sequence.
        /// </summary>
        public int Seq(int ch, int start, string seq, int tr = 0, int vol = 13, string? ins = null)
        {
            int step = start;
            int? insId = ins == null ? null : Ins(ins).Id;
            foreach (var raw in seq.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (raw == "|") continue;
                var parts = raw.Split(':');
                string head = parts[0];
                int len = parts.Length < 2 ? 1 : int.Parse(parts[1]);
                int sound = parts.Length < 3 ? len : int.Parse(parts[2]);
                if (head != "-" && step < Song.LengthSteps)
                    foreach (var one in head.Split('+'))
                    {
                        var n = new Note { Step = step, Length = Math.Min(sound, Song.LengthSteps - step), Volume = vol, Instrument = insId };
                        if (one[0] == '*')
                        {
                            var d = _drums[one[1]];
                            n.Pitch = d.DefaultNote ?? 60;
                            n.Instrument = d.Id;
                            if (one[1] == 'h') n.Volume = Math.Max(1, vol - 3);
                        }
                        else
                        {
                            if (!Music.TryParseNote(one, out int midi)) throw new FormatException($"Bad note '{one}'");
                            n.Pitch = midi + tr;
                        }
                        Song.Channels[ch].Place(n, _con.Channels[ch].Polyphony);
                    }
                step += len;
            }
            return step;
        }

        /// <summary>Places patterns one after another, each with its own transposition / instrument.</summary>
        public int Chain(int ch, int start, int vol, params P[] parts)
        {
            foreach (var part in parts) start = Seq(ch, start, part.Pat, part.Tr, vol, part.Ins);
            return start;
        }

        /// <summary>One character per step: a drum letter or '.' for a rest. Patterns are placed back to back.</summary>
        public int Drums(int ch, int start, int vol, params string[] patterns)
        {
            foreach (var pat in patterns)
                start = Seq(ch, start, string.Join(' ', pat.Select(c => c == '.' ? "-" : "*" + c)), 0, vol);
            return start;
        }
    }

    static string[] Times(int n, string s) => Enumerable.Repeat(s, n).ToArray();

    // ------------------------------------------------------------------ NES: Pixel Crusade (stored project)

    static Song Nes()
    {
        using var stream = typeof(ExampleSongs).Assembly.GetManifestResourceStream("ChipTuneStudio.Examples.nes.json")
            ?? throw new InvalidOperationException("NES example resource missing");
        using var reader = new StreamReader(stream);
        return ProjectIO.FromJson(reader.ReadToEnd());
    }

    // ------------------------------------------------------------------ Famicom + VRC6: gothic baroque in D minor

    static Song Vrc6()
    {
        var b = new B("vrc6", "Moonlit Ramparts", 144, 8, "k=Noise Kick,s=Noise Snare,h=Noise Hat,K=DPCM Kick,S=DPCM Snare");
        const string lead =
            "D5:2 F5:2 A5:2 D6:2 C#6:2 D6:2 A5:4 " +
            "Bb5:2 A5:2 G5:2 F5:2 D5:2 F5:2 Bb5:4 " +
            "C6:2 Bb5:2 A5:2 G5:2 E5:2 G5:2 C6:4 " +
            "C#6:2 A5:2 E5:2 A5:2 C#6:2 E6:2 A5:4 " +
            "D6:2 A5:2 F5:2 A5:2 D6:2 F6:2 E6:2 D6:2 " +
            "D6:2 Bb5:2 F5:2 Bb5:2 D6:2 F6:2 D6:4 " +
            "G5:2 Bb5:2 D6:2 G6:2 E6:2 C#6:2 A5:2 E6:2 " +
            "D6:8 A5:2 F5:2 D5:4";
        b.Ch(0, "Lead");
        b.Seq(0, 0, lead, 0, 13);
        b.Ch(1, "Thin 12.5%");
        b.Seq(1, 2, lead, 0, 6);                                    // echo of the lead

        const string tri = "C3:2 C3:2 C4:2 C3:2 ";
        b.Chain(2, 0, 15, p(tri + tri, 2), p(tri + tri, -2), p(tri + tri), p(tri + tri, -3),
            p(tri + tri, 2), p(tri + tri, -2), p(tri, -5), p(tri, -3), p(tri + tri, 2));

        b.Drums(3, 0, 11, Times(7, "k.h.s.h.k.k.s.h.").Append("k.h.s.h.k.s.ssss").ToArray());
        b.Drums(4, 0, 13, Times(8, "K...S...K.K.S..."));

        b.Ch(5, "VRC6 PWM", 0.8);
        b.Seq(5, 0, "F4:16 D4:16 E4:16 C#4:16 F4:16 D4:16 Bb4:8 C#5:8 F4:16", 0, 8);
        b.Ch(6, "VRC6 PWM", 0.8);
        b.Seq(6, 0, "A4:16 F4:16 G4:16 E4:16 A4:16 F4:16 D5:8 E5:8 A4:16", 0, 8);

        const string sm = "C3 G3 C4 Eb4 G4 Eb4 C4 G3 ", sM = "C3 G3 C4 E4 G4 E4 C4 G3 ";
        b.Ch(7, "VRC6 Saw");
        b.Chain(7, 0, 10, p(sm + sm, 2), p(sM + sM, -2), p(sM + sM), p(sM + sM, -3),
            p(sm + sm, 2), p(sM + sM, -2), p(sm, -5), p(sM, -3), p(sm + sm, 2));
        return b.Song;
    }

    // ------------------------------------------------------------------ Game Boy: cheerful C major

    static Song GameBoy()
    {
        var b = new B("gb", "Pocket Meadow", 132, 8, "k=Noise Kick,s=Noise Snare,h=Noise Hat");
        b.Ch(0, "Lead");
        b.Seq(0, 0,
            "E5:2 G5:2 C6:4 B5:2 G5:2 E5:4 " +
            "D5:2 G5:2 B5:4 A5:2 G5:2 D5:4 " +
            "C5:2 E5:2 A5:4 G5:2 E5:2 C5:4 " +
            "A4:2 C5:2 F5:4 E5:2 D5:2 C5:2 D5:2 " +
            "E5:2 G5:2 C6:4 D6:2 C6:2 G5:4 " +
            "D5:2 G5:2 B5:4 D6:2 B5:2 G5:4 " +
            "A5:2 F5:2 C6:2 A5:2 B5:2 G5:2 D6:2 B5:2 " +
            "C6:6 G5:2 E5:2 G5:2 C6:4");

        const string M = "C4 E4 G4 C5 C4 E4 G4 C5 ", m = "C4 Eb4 G4 C5 C4 Eb4 G4 C5 ";
        b.Ch(1, "Pluck", pan: 1);
        b.Chain(1, 0, 8, p(M + M), p(M + M, -5), p(m + m, -3), p(M + M, -7),
            p(M + M), p(M + M, -5), p(M, -7), p(M, -5), p(M + M));

        const string bass = "C3:2 C4:2 C3:2 C4:2 ";
        b.Ch(2, "Wave Bass");
        b.Chain(2, 0, 15, p(bass + bass), p(bass + bass, -5), p(bass + bass, -3), p(bass + bass, -7),
            p(bass + bass), p(bass + bass, -5), p(bass, -7), p(bass, -5), p(bass + bass));

        b.Drums(3, 0, 11, Times(7, "k.h.s.h.k.h.s.hh").Append("k.h.s.h.k.kss.ss").ToArray());
        return b.Song;
    }

    // ------------------------------------------------------------------ Master System: bright G major

    static Song MasterSystem()
    {
        var b = new B("sms", "Sky Harbor", 138, 8, "k=Noise Kick,s=Noise Snare,h=Noise Hat");
        b.Ch(0, "Lead");
        b.Seq(0, 0,
            "D5:2 G5:2 B5:2 D6:4 B5:2 G5:2 B5:2 " +
            "A5:4 F#5:2 D5:2 F#5:2 A5:2 D6:4 " +
            "B5:2 E5:2 G5:2 B5:4 G5:2 E5:2 G5:2 " +
            "E5:4 G5:2 C6:2 E6:4 D6:2 C6:2 " +
            "D6:2 B5:2 G5:2 D6:4 E6:2 D6:2 B5:2 " +
            "A5:2 D6:2 F#6:4 E6:2 D6:2 A5:4 " +
            "G5:2 E5:2 C6:2 G5:2 E6:2 C6:2 G6:2 E6:2 " +
            "F#6:4 D6:2 A5:2 D6:2 F#6:2 A6:4");

        const string stab = "C4:3 C4:3 C4:2 C4:3 C4:3 C4:2";
        b.Chain(1, 0, 8, p(stab, 7, "Arp Major"), p(stab, 2, "Arp Major"), p(stab, 4, "Arp Minor"), p(stab, 0, "Arp Major"),
            p(stab, 7, "Arp Major"), p(stab, 2, "Arp Major"), p(stab, 0, "Arp Major"), p(stab, 2, "Arp Major"));

        const string bass = "C3:2 C4:2 C3:2 C4:2 C3:2 C4:2 G3:2 C4:2";
        b.Ch(2, "Bass");
        b.Chain(2, 0, 12, p(bass, 7), p(bass, 2), p(bass, 4), p(bass), p(bass, 7), p(bass, 2), p(bass), p(bass, 2));

        b.Drums(3, 0, 11, Times(7, "k.h.s.h.k.h.s.h.").Append("k.h.s.h.k.s.s.ss").ToArray());
        return b.Song;
    }

    // ------------------------------------------------------------------ Atari 2600: two channels, pentatonic riff

    static Song Atari()
    {
        var b = new B("atari2600", "Cavern Hop", 120, 8, "k=Kick,s=Noise Snare,h=Noise Hat");
        const string a = "E4:2 G4:2 A4:2 B4:2 A4:2 G4:2 E4:4 ";
        b.Ch(0, "Lead");
        b.Seq(0, 0,
            a + "E4:2 G4:2 A4:2 D5:2 B4:4 A4:4 " +
            a + "G4:2 A4:2 B4:2 D5:2 E5:4 -:4 " +
            a + "E4:2 G4:2 A4:2 D5:2 B4:4 A4:4 " +
            "E5:2 D5:2 B4:2 A4:2 G4:2 A4:2 B4:4 " +
            "E5:2 D5:2 B4:2 A4:2 G4:2 A4:2 E4:4");

        const string groove = "*k E2 E2 - *s - E2 E2 *k E2 E2 - *s - E2 E2";
        b.Ch(1, "Bass");
        b.Chain(1, 0, 13, p(groove), p(groove), p(groove), p(groove, 3), p(groove), p(groove), p(groove, 3), p(groove));
        return b.Song;
    }

    // ------------------------------------------------------------------ AY-3-8910: fast E minor with octave arps

    static Song Ay()
    {
        var b = new B("ay", "Spectrum Sprint", 150, 8, "k=Kick,s=Snare,h=Noise Hat");
        b.Ch(0, "Lead");
        b.Seq(0, 0,
            "E5:2 G5:2 B5:2 E6:2 D6:2 B5:2 G5:2 B5:2 " +
            "C6:4 G5:2 E5:2 G5:2 C6:2 E6:4 " +
            "D6:2 A5:2 F#5:2 A5:2 D6:2 F#6:2 E6:2 D6:2 " +
            "D#6:4 B5:2 F#5:2 B5:2 D#6:2 F#6:4 " +
            "G6:2 E6:2 B5:2 E6:2 G6:2 F#6:2 E6:2 D6:2 " +
            "E6:4 C6:2 G5:2 C6:2 E6:2 G6:4 " +
            "F#6:2 D6:2 A5:2 D6:2 F#6:2 A6:2 G6:2 F#6:2 " +
            "F#6:4 D#6:4 B5:4 B5:2 D#6:2");

        const string groove = "*k C2 C3 C2 *s C2 C3 C2 *k C2 C3 C2 *s C2 C3 C3";
        b.Ch(1, "Bass");
        b.Chain(1, 0, 13, p(groove, 4), p(groove), p(groove, 2), p(groove, -1), p(groove, 4), p(groove), p(groove, 2), p(groove, -1));

        const string stab = "C4:3 C4:3 C4:2 C4:3 C4:3 C4:2";
        b.Ch(2, "Arp Minor");
        b.Chain(2, 0, 9, p(stab, 4, "Arp Minor"), p(stab, 0, "Arp Major"), p(stab, 2, "Arp Major"), p(stab, -1, "Arp Major"),
            p(stab, 4, "Arp Minor"), p(stab, 0, "Arp Major"), p(stab, 2, "Arp Major"), p(stab, -1, "Arp Major"));
        return b.Song;
    }

    // ------------------------------------------------------------------ C64: PWM lead over a saw bass with shared drums

    static Song C64()
    {
        var b = new B("c64", "Datasette Dreams", 125, 8, "k=Kick,s=Snare,h=Hat");
        b.Ch(0, "Pulse Lead");
        b.Seq(0, 0,
            "A4:4 C5:2 E5:2 A5:4 G5:2 E5:2 " +
            "F5:6 A5:2 C6:4 A5:2 F5:2 " +
            "G5:4 B5:2 D6:2 B5:4 G5:2 D5:2 " +
            "E5:6 G5:2 B5:4 E5:4 " +
            "A5:2 E5:2 C6:2 A5:2 E6:4 D6:2 C6:2 " +
            "C6:2 A5:2 F5:2 A5:2 C6:4 F6:4 " +
            "D6:2 B5:2 G5:2 B5:2 D6:2 G6:2 F6:2 D6:2 " +
            "E6:4 C6:2 A5:2 A5:8");

        const string groove = "*k C2 C2 C3 *s C2 C3 C2 *k C2 *k C3 *s C2 C3 *h";
        b.Ch(1, "Saw Bass");
        b.Chain(1, 0, 13, p(groove, -3), p(groove, 5), p(groove, 7), p(groove, 4), p(groove, -3), p(groove, 5), p(groove, 7), p(groove, -3));

        const string pad = "C4:6 C4:6 C4:4";
        b.Ch(2, "Arp Minor");
        b.Chain(2, 0, 9, p(pad, -3, "Arp Minor"), p(pad, 5, "Arp Major"), p(pad, 7, "Arp Major"), p(pad, 4, "Arp Minor"),
            p(pad, -3, "Arp Minor"), p(pad, 5, "Arp Major"), p(pad, 7, "Arp Major"), p(pad, -3, "Arp Minor"));
        return b.Song;
    }

    // ------------------------------------------------------------------ PC Engine: six-channel F major

    static Song PcEngine()
    {
        var b = new B("pce", "Turbo Shoreline", 128, 8, "k=Kick,s=Noise Snare,h=Noise Hat");
        b.Ch(0, "Square Lead");
        b.Seq(0, 0,
            "A5:2 C6:2 F6:4 E6:2 C6:2 A5:4 " +
            "F5:2 A5:2 D6:4 C6:2 A5:2 F5:4 " +
            "D5:2 F5:2 Bb5:4 A5:2 G5:2 F5:2 D5:2 " +
            "E5:2 G5:2 C6:2 E6:2 D6:2 C6:2 G5:4 " +
            "A5:2 C6:2 F6:2 A6:2 G6:2 F6:2 C6:4 " +
            "D6:2 F6:2 A6:4 F6:2 D6:2 A5:4 " +
            "Bb5:2 D6:2 G6:2 D6:2 C6:2 E6:2 G6:2 E6:2 " +
            "F6:8 C6:2 A5:2 F5:4");

        const string M = "C4 E4 G4 C5 G4 E4 C5 G4 ", m = "C4 Eb4 G4 C5 G4 Eb4 C5 G4 ";
        b.Ch(1, "Pluck");
        b.Chain(1, 0, 9, p(M + M, 5), p(m + m, 2), p(M + M, -2), p(M + M),
            p(M + M, 5), p(m + m, 2), p(m, -5), p(M), p(M + M, 5));

        const string bass = "C2:3 C2:3 C3:2 ";
        b.Ch(2, "Wave Bass");
        b.Chain(2, 0, 14, p(bass + bass, 5), p(bass + bass, 2), p(bass + bass, -2), p(bass + bass),
            p(bass + bass, 5), p(bass + bass, 2), p(bass, -5), p(bass), p(bass + bass, 5));

        b.Ch(3, "Organ");
        b.Seq(3, 0, "A4:16 F4:16 D4:16 E4:16 A4:16 F4:16 Bb4:8 E4:8 A4:16", 0, 7);

        b.Drums(4, 0, 11, Times(7, "..h.s.h...h.s.hh").Append("..h.s.h...s.ssss").ToArray());
        b.Drums(5, 0, 14, Times(8, "k.......k.k....."));
        return b.Song;
    }

    // ------------------------------------------------------------------ Genesis: driving FM rock in E minor

    static Song Genesis()
    {
        var b = new B("genesis", "Chrome Highway", 132, 8, "k=FM Kick,t=FM Tom,s=Noise Snare,h=Noise Hat");
        const string lead =
            "E5:3 G5:3 B5:2 A5:3 G5:3 E5:2 " +
            "D5:2 E5:2 G5:2 B5:2 D6:4 B5:4 " +
            "C6:3 B5:3 G5:2 E5:3 G5:3 C6:2 " +
            "D6:4 A5:2 F#5:2 A5:2 D6:2 F#6:4 " +
            "E6:3 D6:3 B5:2 G5:3 B5:3 E6:2 " +
            "D6:2 B5:2 G5:2 B5:2 D6:2 G6:2 F#6:2 D6:2 " +
            "E6:2 C6:2 G5:2 C6:2 F#6:2 D6:2 A5:2 D6:2 " +
            "E6:8 B5:2 G5:2 E5:4";
        b.Ch(0, "FM Lead");
        b.Seq(0, 0, lead);

        const string m = "-:2 Eb4:2 -:2 G4:2 - C5:2 - G4:2 -:2 ", M = "-:2 E4:2 -:2 G4:2 - C5:2 - G4:2 -:2 ";
        const string M8 = "-:2 E4:2 -:2 G4:2 ";
        b.Ch(1, "FM E.Piano");
        b.Chain(1, 0, 11, p(m, 4), p(m, 4), p(M), p(M, 2), p(m, 4), p(M, -5), p(M8), p(M8, 2), p(m, 4));

        const string bass = "C2 C2 C3 C2 C2 C3 C2 C3 ";
        b.Ch(2, "FM Bass");
        b.Chain(2, 0, 14, p(bass + bass, 4), p(bass + bass, 4), p(bass + bass), p(bass + bass, 2),
            p(bass + bass, 4), p(bass + bass, -5), p(bass), p(bass, 2), p(bass + bass, 4));

        b.Ch(3, "FM Strings", 0.8);
        b.Seq(3, 0, "G4:32 E4:16 F#4:16 G4:16 B4:16 E4:8 F#4:8 G4:16", 0, 9);
        b.Ch(4, "FM Strings", 0.8);
        b.Seq(4, 0, "B4:32 G4:16 A4:16 B4:16 D5:16 G4:8 A4:8 B4:16", 0, 9);

        b.Drums(5, 0, 14, Times(7, "k...k...k...k.k.").Append("k...k...k.t.t.tt").ToArray());
        b.Ch(6, "PSG Lead");
        b.Seq(6, 3, lead, 0, 5);                                    // PSG echo of the FM lead
        b.Drums(9, 0, 11, Times(8, "..h.s.h...h.s.h."));
        return b.Song;
    }

    // ------------------------------------------------------------------ SNES: gentle overworld theme with echo

    static Song Snes()
    {
        var b = new B("snes", "Mistwood Overworld", 108, 8, "k=Kick,s=Snare,h=Hat");
        b.Song.EchoEnabled = true;
        b.Ch(0, "Flute");
        b.Seq(0, 0,
            "F#5:4 A5:2 D6:6 C#6:2 A5:2 " +
            "E5:4 A5:2 C#6:6 B5:2 A5:2 " +
            "D5:4 F#5:2 B5:6 A5:2 F#5:2 " +
            "G5:4 B5:2 D6:4 B5:2 A5:2 G5:2 " +
            "F#5:2 A5:2 D6:2 F#6:6 E6:2 D6:2 " +
            "C#6:2 E6:2 A6:6 G6:2 E6:2 C#6:2 " +
            "B5:2 D6:2 G6:4 E6:2 C#6:2 A5:4 " +
            "D6:12 -:4", 0, 14);

        const string M = "C3:2 G3:2 C4:2 E4:2 G4:2 E4:2 C4:2 G3:2", m = "C3:2 G3:2 C4:2 Eb4:2 G4:2 Eb4:2 C4:2 G3:2";
        const string M8 = "C3:2 G3:2 C4:2 E4:2";
        b.Ch(1, "Piano");
        b.Chain(1, 0, 10, p(M, 2), p(M, -3), p(m, -1), p(M, -5), p(M, 2), p(M, -3), p(M8, -5), p(M8, -3), p(M, 2));

        const string bass = "C2:6 C2:2 G2:4 C2:4", bass8 = "C2:6 C2:2";
        b.Ch(2, "Bass");
        b.Chain(2, 0, 13, p(bass, 2), p(bass, -3), p(bass, -1), p(bass, -5), p(bass, 2), p(bass, -3), p(bass8, -5), p(bass8, -3), p(bass, 2));

        b.Ch(3, "Strings");
        b.Seq(3, 0, "F#4:16 C#4:16 D4:16 B3:16 F#4:16 C#4:16 B3:8 C#4:8 F#4:16", 0, 9);
        b.Ch(4, "Strings");
        b.Seq(4, 0, "A4:16 E4:16 F#4:16 D4:16 A4:16 E4:16 D4:8 E4:8 A4:16", 0, 9);

        b.Drums(5, 0, 11, Times(8, "h...h.h.h...h.hh"));
        b.Drums(6, 0, 12, Times(8, "k.......s.....k."));

        b.Ch(7, "Bell");
        b.Seq(7, 64, "-:4 A6:4 F#6:4 D6:4 -:4 A6:4 E6:4 C#6:4 D6:4 B5:4 E6:4 C#6:4 D6:4 A5:4 F#5:4 D5:4", 0, 8);
        return b.Song;
    }

    // ------------------------------------------------------------------ Amiga: four-channel tracker groove

    static Song Amiga()
    {
        var b = new B("amiga", "Paula's Groove", 125, 8, "k=Kick,s=Snare,h=Hat,t=Tom");
        const string bass = "C2:2 - C2 C3:2 C2:2 -:2 C2:2 Bb2:2 C3:2";
        b.Ch(0, "Bass");
        b.Chain(0, 0, 14, p(bass, -3), p(bass, -3), p(bass, -7), p(bass, -5), p(bass, -3), p(bass, -3), p(bass, -7), p(bass, -8));

        b.Ch(1, "Square Lead");
        b.Seq(1, 0,
            "A4:2 C5:2 E5:2 A5:4 G5:2 E5:2 G5:2 " +
            "A5:6 E5:2 C5:4 E5:4 " +
            "F5:2 A5:2 C6:2 F6:4 E6:2 C6:2 A5:2 " +
            "B5:2 D6:2 G6:4 F6:2 D6:2 B5:4 " +
            "A5:2 C6:2 E6:2 A6:4 G6:2 E6:2 C6:2 " +
            "E6:6 C6:2 A5:4 E5:4 " +
            "F5:2 A5:2 C6:2 A5:2 F6:2 C6:2 A5:2 C6:2 " +
            "E6:2 B5:2 G#5:2 B5:2 E6:4 G#5:4", 0, 12);

        b.Drums(2, 0, 13, Times(7, "k.h.s.h.k.khs.h.").Append("k.h.s.h.k.s.sstt").ToArray());

        const string stab = "C4:4 -:2 C4:2 -:2 C4:4 C4:2";
        b.Chain(3, 0, 9, p(stab, -3, "Arp Minor"), p(stab, -3, "Arp Minor"), p(stab, 5, "Arp Major"), p(stab, 7, "Arp Major"),
            p(stab, -3, "Arp Minor"), p(stab, -3, "Arp Minor"), p(stab, 5, "Arp Major"), p(stab, 4, "Arp Major"));
        return b.Song;
    }

    // ------------------------------------------------------------------ Chip Studio: polyphonic synth-pop in A minor

    static Song Studio()
    {
        var b = new B("studio", "Neon Arcade Skyline", 112, 16,
            "k=Kick,s=Snare,c=Clap,h=Hat,o=Open Hat,T=Tom Hi,t=Tom Mid,l=Tom Low,x=Crash,r=Rim,a=Shaker");
        b.Song.EchoEnabled = true;

        // four-note voicings; bars 1-8 = A section, bars 9-16 = B section, the E7 in bar 16 leads back to bar 1
        const string Am = "A3+C4+E4+G4", F = "F3+A3+C4+E4", C = "G3+C4+E4+G4", G = "G3+B3+D4+G4", E = "G#3+B3+D4+E4";
        string[] prog = { Am, F, C, G, Am, F, C, E, F, G, Am, C, F, G, Am, E };
        int[] root = { -3, 5, 0, -5, -3, 5, 0, 4, 5, -5, -3, 0, 5, -5, -3, 4 }; // bass transposition from C2

        const string lead =
            "E5:4 A5:2 C6:2 B5:4 A5:2 G5:2 " +
            "A5:6 F5:2 C6:4 A5:4 " +
            "G5:4 C6:2 E6:2 D6:4 C6:2 G5:2 " +
            "B5:6 G5:2 D6:4 B5:2 D6:2 " +
            "E6:4 C6:2 A5:2 E6:2 D6:2 C6:2 B5:2 " +
            "C6:6 A5:2 F5:2 A5:2 C6:4 " +
            "E6:2 D6:2 C6:2 G5:2 C6:4 E6:4 " +
            "E6:2 B5:2 G#5:2 B5:2 E6:4 G#6:4 " +
            "A5:3 C6:3 F6:2 E6:3 C6:3 A5:2 " +
            "B5:3 D6:3 G6:2 F6:3 D6:3 B5:2 " +
            "C6:2 E6:2 A6:4 G6:2 E6:2 C6:4 " +
            "G6:6 E6:2 C6:2 E6:2 G6:4 " +
            "A6:3 F6:3 C6:2 A5:3 C6:3 F6:2 " +
            "G6:3 D6:3 B5:2 D6:2 G6:2 B6:4 " +
            "A6:8 E6:2 C6:2 A5:4 " +
            "G#5:2 B5:2 E6:2 G#6:2 B6:4 -:4";
        b.Ch(0, "Square Lead", 0.85);
        b.Seq(0, 0, lead, 0, 13);
        b.Ch(1, "Thin Lead", 0.8);
        b.Seq(1, 3, lead, 0, 5);                                    // dotted-eighth echo of the lead

        b.Ch(2, "Chip Keys", 0.55);
        b.Ch(3, "PWM Pad", 0.6);
        b.Ch(4, "FM E.Piano", 0.85);
        b.Ch(5, "Arp Pluck");
        b.Ch(6, "Pulse Bass", 0.8);
        b.Ch(7, "Sub Bass", 0.8);
        int[] order = { 0, 1, 2, 3, 2, 1, 0, 1, 2, 3, 2, 1, 2, 3, 2, 1 };
        for (int bar = 0; bar < 16; bar++)
        {
            string c = prog[bar];
            int at = bar * 16;
            b.Seq(2, at, $"{c}:3 {c}:3 {c}:2 -:2 {c}:2 {c}:2 -:2", 0, 9);          // rhythmic chord stabs
            b.Seq(3, at, $"{c}:16", 0, 7);                                          // sustained pad chord
            if (bar >= 8) b.Seq(4, at, $"{c}:6 {c}:10", 12, 8);                     // e-piano chords an octave up
            if (bar >= 4)
            {
                var tones = c.Split('+');
                b.Seq(5, at, string.Join(' ', order.Select(o => tones[o] + ":1:3")), 12, 8); // ringing broken chord
            }
            b.Seq(6, at, "C2:3 C2:3 C3:2 C2:2 C2:2 C3:2 C2:2", root[bar], 13);
            if (bar >= 8) b.Seq(7, at, "C2:16", root[bar], 12);
        }

        b.Seq(8, 7 * 16 + 8, "C4:8", 0, 6, "Riser");
        b.Seq(8, 15 * 16 + 8, "C4:8", 0, 7, "Riser");

        // one polyphonic drum track: kick/snare line, then crash and claps layered on top of it
        b.Drums(9, 0, 15, Times(7, "k...s.k.k...s...").Append("k...s.k.k.T.t.ll")
            .Concat(Times(7, "k...s.k.k.k.s...")).Append("k...s.k.T.T.t.ls").ToArray());
        b.Seq(9, 0, "*x:4", 0, 10);
        b.Seq(9, 128, "*x:4", 0, 11);
        b.Drums(9, 128, 9, Times(8, "....c.......c..."));
        b.Drums(10, 0, 13, Times(16, "h.h.h.h.h.h.h.ho"));
        b.Drums(11, 0, 8, Times(8, "..r....r..r.....").Concat(Times(8, "a.aaa.aaa.aaa.aa")).ToArray());
        return b.Song;
    }

    // ------------------------------------------------------------------ Chip Studio showcase: synth features, D minor

    /// <summary>
    /// "Midnight Operator": 20 bars in D minor on the studio console that use the synth features - DX e-piano chords,
    /// a filtered analog bass and a pad ducked by the kick (sidechain), a filter-cutoff automation sweep on the pad,
    /// a supersaw lead, reverb / ping-pong delay / chorus sends, a master compressor and the look-ahead limiter.
    /// </summary>
    public static Song CreateShowcase()
    {
        var b = new B("studio", "Midnight Operator", 118, 20, "k=Kick,s=Snare,c=Clap,h=Hat,o=Open Hat,a=Shaker,x=Crash");
        var s = b.Song;
        s.EchoEnabled = false; // the song delay / reverb replace the console echo
        s.Fx = new SongFx
        {
            Reverb = new ReverbSettings { Size = 0.7, DecaySeconds = 2.6, Damping = 0.5, PreDelayMs = 20, LowCutHz = 180, Level = 0.5 },
            Delay = new DelaySettings { TimeSteps = 3, Feedback = 0.42, PingPong = true, LowCutHz = 250, HighCutHz = 5000, Level = 0.55 },
            Chorus = new ChorusSettings { RateHz = 0.5, DepthMs = 3, Voices = 2, Level = 0.6 },
            Compressor = new CompressorSettings { ThresholdDb = -18, Ratio = 2.5, AttackMs = 20, ReleaseMs = 200, MakeupDb = 8 },
            Limiter = new LimiterSettings { CeilingDb = -0.5, ReleaseMs = 150 },
        };

        // rootless four-note voicings with one or two voices moving between chords; the bass plays the roots
        const string Dm9 = "F3+A3+C4+E4", Bb9 = "F3+A3+C4+D4", F9 = "G3+A3+C4+E4", C69 = "G3+A3+D4+E4", Gm9 = "F3+A3+Bb3+D4",
                     Asus = "G3+A3+D4+E4", A7 = "G3+A3+C#4+E4";
        string[] prog = { Dm9, Bb9, F9, C69, Dm9, Bb9, Gm9, Asus };
        int[] root = { 2, -2, 5, 0, 2, -2, -5, -3 }; // bass transposition from C2
        const int Lead = 0, Pad = 3, Keys = 4, Arp = 5, Bass = 6, Fx = 8, Kick = 9, Drums = 10, Perc = 11;

        b.Ch(Lead, "Supersaw Lead", 1.1, 0.05);
        b.Ch(Pad, "Juno Pad", 0.6, 0.2);
        b.Ch(Keys, "DX E.Piano", 0.9, -0.2);
        b.Ch(Arp, "Filter Pluck", 0.8, 0.35);
        b.Ch(Bass, "Analog Bass", 1.1, 0);
        b.Ch(Fx, "Noise Sweep FX", 1.0, -0.3);
        b.Ch(Kick, "Kick", 2.2, 0);
        b.Ch(Drums, "Hat", 1.6, 0.1);
        b.Ch(Perc, "Shaker", 1.2, -0.25);

        var ch = s.Channels;
        ch[Lead].DelaySend = 0.35; ch[Lead].ReverbSend = 0.25;
        ch[Pad].ChorusSend = 0.6; ch[Pad].ReverbSend = 0.35;
        ch[Keys].ChorusSend = 0.35; ch[Keys].ReverbSend = 0.3;
        ch[Arp].DelaySend = 0.45; ch[Arp].ReverbSend = 0.2;
        ch[Drums].ReverbSend = 0.12;
        ch[Fx].ReverbSend = 0.4;
        // sidechain: the kick track ducks pad, bass and keys
        ch[Pad].Duck = new DuckSettings { Source = Kick, Depth = 0.55, AttackMs = 4, ReleaseMs = 170 };
        ch[Bass].Duck = new DuckSettings { Source = Kick, Depth = 0.5, AttackMs = 4, ReleaseMs = 130 };
        ch[Keys].Duck = new DuckSettings { Source = Kick, Depth = 0.25, AttackMs = 4, ReleaseMs = 150 };
        ch[Pad].Eq = new ChannelEq { LowCutHz = 140 };
        ch[Arp].Eq = new ChannelEq { LowCutHz = 250, HighShelfDb = 2 };
        // filter sweeps on the pad: opens during the intro, opens further through the second half, closes for the loop
        ch[Pad].Automation = new List<AutomationLane>
        {
            new()
            {
                Param = "cutoff", Curve = "smooth",
                Points = { new() { Step = 0, Value = -30 }, new() { Step = 64, Value = 0 }, new() { Step = 192, Value = 0 },
                           new() { Step = 288, Value = 22 }, new() { Step = 319, Value = 0 } },
            },
        };
        ch[Arp].Automation = new List<AutomationLane>
        {
            new() { Param = "volume", Points = { new() { Step = 64, Value = 0.45 }, new() { Step = 128, Value = 0.8 } } },
        };

        string[] lead =
        {
            "A4:3 D5:3 F5:2 E5:4 D5:2 C5:2",
            "D5:6 C5:2 A4:4 F4:2 A4:2",
            "C5:3 E5:3 G5:2 F5:4 E5:2 C5:2",
            "E5:6 D5:2 G4:4 D5:2 E5:2",
            "F5:3 A5:3 D6:2 C6:4 A5:2 F5:2",
            "A5:6 G5:2 F5:4 D5:2 F5:2",
            "Bb5:3 A5:3 G5:2 F5:4 D5:2 Bb4:2",
            "E5:4 D5:4 C#5:4 E5:2 A5:2",
        };
        int[] order = { 0, 1, 2, 3, 2, 1, 2, 3, 0, 1, 2, 3, 2, 3, 2, 1 };

        for (int bar = 0; bar < 20; bar++)
        {
            int at = bar * 16, i = (bar + 4) % 8;   // bars 5-12 and 13-20 play the 8-chord progression; the intro its first four chords
            if (bar < 4) i = bar;
            string c = prog[i];
            bool turn = i == 7;                      // A7sus4 resolving to A7 in the second half of the bar

            // pad: one long chord per bar
            if (turn) b.Seq(Pad, at, $"{Asus}:8 {A7}:8", 0, 8); else b.Seq(Pad, at, $"{c}:16", 0, 8);
            // DX e-piano comping
            if (turn) b.Seq(Keys, at, $"{Asus}:6 -:2 {A7}:4 {A7}:4", 0, 10);
            else b.Seq(Keys, at, bar < 4 ? $"{c}:10 {c}:6" : $"{c}:6 {c}:4 -:2 {c}:4", 0, 10);

            if (bar < 4) continue;
            // analog bass: syncopated roots with octave jumps
            b.Seq(Bass, at, "C2:3 C2:3 C3:2 C2:3 C2:3 C3:2", root[i], 13);
            // plucked broken chord an octave up
            var tones = (turn ? A7 : c).Split('+');
            b.Seq(Arp, at, string.Join(' ', order.Select(o => tones[o] + ":1:2")), 12, 10);
            if (bar >= 12) b.Seq(Lead, at, lead[bar - 12], 0, 11);
        }

        b.Seq(Fx, 48, "C5:16", 0, 9);       // riser into bar 5
        b.Seq(Fx, 176, "C5:16", 0, 9);      // riser into bar 13
        b.Drums(Kick, 64, 15, Times(16, "k...k...k...k..."));
        b.Drums(Drums, 32, 12, Times(2, "..h...h...h...h."));
        b.Drums(Drums, 64, 12, Times(7, "..h.c.h...h.c.ho").Append("..h.c.h...h.c.cc").Concat(Times(7, "..h.c.hh..h.c.ho")).Append("..h.c.h.s.s.ssss").ToArray());
        b.Seq(Drums, 64, "*x:8", 0, 9);
        b.Seq(Drums, 192, "*x:8", 0, 10);
        b.Drums(Perc, 192, 8, Times(8, "a.aaa.aaa.aaa.aa"));
        return s;
    }
}
