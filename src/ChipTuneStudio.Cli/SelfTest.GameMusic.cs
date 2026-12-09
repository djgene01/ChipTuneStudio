using System.Text;
using ChipTuneStudio.Core;
using ChipTuneStudio.Core.GameMusic;

namespace ChipTuneStudio.Cli;

// Game music import (NSF, SPC, VGM): small files built here, with a known melody and tempo, go through the real
// emulators and decoders; the imported song must have the same notes, tempo and loop.
static partial class SelfTest
{
    /// <summary>The test melody: 32 notes, one every 2 rows (8th notes), 4 bars long; it repeats.</summary>
    static readonly int[] GmMelody =
    {
        60, 64, 67, 72, 71, 67, 64, 62, 60, 65, 69, 72, 74, 72, 69, 65,
        59, 62, 67, 71, 74, 71, 67, 62, 60, 64, 67, 72, 76, 72, 67, 64,
    };

    static double Hz(int midi) => 440 * Math.Pow(2, (midi - 69) / 12.0);

    /// <summary>
    /// An NSF whose play routine (60 Hz) starts a note every 12 frames (speed 6, 2 rows): pulse 1 plays the melody,
    /// the triangle the melody two octaves down, the noise channel a hit on every other note. 150 bpm.
    /// </summary>
    public static byte[] BuildTestNsf()
    {
        var mem = new byte[0x200]; // $8000..$81FF
        byte[] init = { 0xA9, 0x00, 0x85, 0x00, 0x85, 0x01, 0xA9, 0x0F, 0x8D, 0x15, 0x40, 0x60 };
        Array.Copy(init, mem, init.Length);
        byte[] play =
        {
            0xA5, 0x00, 0xD0, 0x45,             // LDA $00 ; BNE skip
            0xA6, 0x01,                         // LDX $01
            0xA9, 0xBF, 0x8D, 0x00, 0x40,       // duty 50 %, halt, constant volume 15
            0xBD, 0x00, 0x81, 0x8D, 0x02, 0x40, // pulse period low
            0xBD, 0x20, 0x81, 0x8D, 0x03, 0x40, // pulse period high (starts the note)
            0xA9, 0xFF, 0x8D, 0x08, 0x40,       // triangle: hold
            0xBD, 0x40, 0x81, 0x8D, 0x0A, 0x40,
            0xBD, 0x60, 0x81, 0x8D, 0x0B, 0x40,
            0x8A, 0x29, 0x01, 0xD0, 0x0F,       // TXA ; AND #1 ; BNE nonoise
            0xA9, 0x3F, 0x8D, 0x0C, 0x40,
            0xA9, 0x0C, 0x8D, 0x0E, 0x40,       // noise period 12 (a kick)
            0xA9, 0x08, 0x8D, 0x0F, 0x40,
            0xE8, 0xE0, 0x20, 0xD0, 0x02, 0xA2, 0x00, 0x86, 0x01, // INX ; wrap at 32 ; STX $01
            0xA9, 0x0C, 0x85, 0x00,             // 12 frames to the next note
            0xC6, 0x00, 0x60,                   // skip: DEC $00 ; RTS
        };
        Array.Copy(play, 0, mem, 0x10, play.Length);
        for (int i = 0; i < 32; i++)
        {
            int p = (int)Math.Round(NesApu.NtscClock / (16 * Hz(GmMelody[i]))) - 1;
            int t = (int)Math.Round(NesApu.NtscClock / (32 * Hz(GmMelody[i] - 24))) - 1;
            mem[0x100 + i] = (byte)p; mem[0x120 + i] = (byte)(((p >> 8) & 7) | 0x08);
            mem[0x140 + i] = (byte)t; mem[0x160 + i] = (byte)(((t >> 8) & 7) | 0x08);
        }
        var h = new byte[0x80];
        Encoding.ASCII.GetBytes("NESM\u001A").CopyTo(h, 0);
        h[5] = 1; h[6] = 1; h[7] = 1;
        h[8] = 0x00; h[9] = 0x80; h[0x0A] = 0x00; h[0x0B] = 0x80; h[0x0C] = 0x10; h[0x0D] = 0x80;
        Encoding.ASCII.GetBytes("Selftest Theme").CopyTo(h, 0x0E);
        Encoding.ASCII.GetBytes("ChipTune Studio").CopyTo(h, 0x2E);
        h[0x6E] = 0x1A; h[0x6F] = 0x41; // 16666 us
        h[0x78] = 0x20; h[0x79] = 0x4E;
        return h.Concat(mem).ToArray();
    }

    /// <summary>
    /// An SPC whose program waits on timer 0 (80 Hz) and every 20 ticks (0.25 s: 8th notes at
    /// 120 bpm) sets voice 0's pitch from a table and keys it on; every 4th note also keys on voice 1, a noise
    /// burst. Voice 0 plays a looping square wave of 32 samples (1000 Hz at pitch $1000).
    /// </summary>
    public static byte[] BuildTestSpc()
    {
        var ram = new byte[0x10000];
        var code = new List<byte>();
        var labels = new Dictionary<string, int>();
        var fix = new List<(int At, string Label)>();
        const int org = 0x0500;
        void B(params byte[] b) => code.AddRange(b);
        void L(string name) => labels[name] = org + code.Count;
        void Rel(byte op, string label) { code.Add(op); fix.Add((code.Count, label)); code.Add(0); }
        B(0x8F, 100, 0xFA);           // timer 0 target 100 (8000 / 100 = 80 Hz)
        B(0x8F, 0x01, 0xF1);          // start timer 0
        B(0xCD, 0x00);                // MOV X,#0
        B(0x8F, 0x00, 0x10);          // ticks = 0
        L("loop");
        B(0xE4, 0xFD);                // MOV A,$FD
        Rel(0xF0, "loop");            // BEQ loop
        B(0x60, 0x84, 0x10, 0xC4, 0x10); // CLRC ; ADC A,$10 ; MOV $10,A
        B(0x68, 20);                  // CMP A,#20
        Rel(0x90, "loop");            // BCC loop
        B(0x8F, 0x00, 0x10);
        B(0x8F, 0x02, 0xF2, 0xF5, 0x00, 0x06, 0xC4, 0xF3); // pitch low
        B(0x8F, 0x03, 0xF2, 0xF5, 0x01, 0x06, 0xC4, 0xF3); // pitch high
        B(0x8F, 0x4C, 0xF2, 0x8F, 0x01, 0xF3);             // KON voice 0
        B(0x7D, 0x28, 0x06);          // MOV A,X ; AND A,#6
        Rel(0xD0, "nodrum");
        B(0x8F, 0x4C, 0xF2, 0x8F, 0x02, 0xF3);             // KON voice 1
        L("nodrum");
        B(0x3D, 0x3D, 0xC8, 64);      // INC X ; INC X ; CMP X,#64
        Rel(0xD0, "next");
        B(0xCD, 0x00);
        L("next");
        Rel(0x2F, "loop");            // BRA loop
        foreach (var (at, label) in fix) code[at] = (byte)(sbyte)(labels[label] - (org + at + 1));
        code.CopyTo(ram, org);
        for (int i = 0; i < 32; i++)
        {
            int p = (int)Math.Round(4096 * Hz(GmMelody[i]) / 1000.0);
            ram[0x600 + 2 * i] = (byte)p; ram[0x601 + 2 * i] = (byte)(p >> 8);
        }
        // sample directory at $0200: 0 = square (loops), 1 = noise (one shot)
        ram[0x200] = 0x00; ram[0x201] = 0x03; ram[0x202] = 0x00; ram[0x203] = 0x03;
        ram[0x204] = 0x00; ram[0x205] = 0x07; ram[0x206] = 0x00; ram[0x207] = 0x07;
        ram[0x300] = 0xC0; for (int i = 1; i <= 8; i++) ram[0x300 + i] = 0x77;
        ram[0x309] = 0xC3; for (int i = 1; i <= 8; i++) ram[0x309 + i] = 0x99;
        var rnd = new Random(7);
        for (int blk = 0; blk < 40; blk++)
        {
            ram[0x700 + blk * 9] = (byte)(blk == 39 ? 0xC1 : 0xC0);
            for (int i = 1; i <= 8; i++) ram[0x700 + blk * 9 + i] = (byte)rnd.Next(256);
        }
        var dsp = new byte[128];
        dsp[0x00] = 0x7F; dsp[0x01] = 0x7F; dsp[0x04] = 0;      // voice 0
        dsp[0x10] = 0x60; dsp[0x11] = 0x60; dsp[0x14] = 1;      // voice 1
        dsp[0x5D] = 0x02; dsp[0x0C] = 0x7F; dsp[0x1C] = 0x7F;
        var f = new byte[0x10200];
        Encoding.ASCII.GetBytes("SNES-SPC700 Sound File Data v0.30").CopyTo(f, 0);
        f[0x21] = 26; f[0x22] = 26; f[0x23] = 27; f[0x24] = 30;
        f[0x25] = org & 0xFF; f[0x26] = org >> 8; f[0x2B] = 0xEF;
        ram.CopyTo(f, 0x100);
        dsp.CopyTo(f, 0x10100);
        return f;
    }

    /// <summary>
    /// A VGM: YM2612 channel 1 plays the melody (key off / on per note), PSG tone 1 the melody an octave down, PSG noise a
    /// hit every other note; a note every 0.25 s (8th notes at 120 bpm), 4 passes.
    /// </summary>
    public static byte[] BuildTestVgm()
    {
        var o = new List<byte>();
        void Fm(int reg, int v) { o.Add(0x52); o.Add((byte)reg); o.Add((byte)v); }
        void Psg(int v) { o.Add(0x50); o.Add((byte)v); }
        const double clock = 7670453, psgClock = 3579545;
        Fm(0xB0, 0x00);        // algorithm 0: operator 4 is the carrier
        Fm(0x4C, 0x00);        // carrier total level 0 (loud)
        for (int pass = 0; pass < 4; pass++)
            for (int i = 0; i < 32; i++)
            {
                int m = GmMelody[i];
                Fm(0x28, 0x00);    // key off
                int block = 4;
                int fnum = (int)Math.Round(Hz(m) * 144 * (1 << (21 - block)) / clock);
                Fm(0xA4, (block << 3) | (fnum >> 8)); Fm(0xA0, fnum & 0xFF);
                Fm(0x28, 0xF0);    // key on, all operators
                int n = (int)Math.Round(psgClock / (32 * Hz(m - 12)));
                Psg(0x80 | (n & 15)); Psg((n >> 4) & 0x3F); Psg(0x90); // tone 1, volume full
                if (i % 2 == 0) { Psg(0xE4); Psg(0xF0); } else Psg(0xFF);   // noise: white, fastest; full / off
                o.Add(0x61); o.Add(0x11); o.Add(0x2B); // wait 11025 samples (0.25 s)
            }
        o.Add(0x66);
        var h = new byte[0x40];
        Encoding.ASCII.GetBytes("Vgm ").CopyTo(h, 0);
        BitConverter.GetBytes(0x40 + o.Count - 4).CopyTo(h, 4);
        BitConverter.GetBytes(0x150).CopyTo(h, 8);
        BitConverter.GetBytes((int)psgClock).CopyTo(h, 0x0C);
        BitConverter.GetBytes(4 * 32 * 11025).CopyTo(h, 0x18);
        BitConverter.GetBytes((int)clock).CopyTo(h, 0x2C);
        BitConverter.GetBytes(0x40 - 0x34).CopyTo(h, 0x34);
        return h.Concat(o).ToArray();
    }

    static List<int> Melody(Song song, string channel) =>
        song.Channels.First(c => c.Name == channel).Notes.OrderBy(n => n.Step).Select(n => n.Pitch).ToList();

    static void GameMusic()
    {
        // ---- NSF -> nes
        var nsf = GameMusicImport.Import(BuildTestNsf(), "test", null, out var r1);
        var lead = Melody(nsf, "Pulse 1");
        Check(r1.Format == "NSF" && r1.Console == "nes" && r1.Title == "Selftest Theme", $"gamemusic nsf: read as NSF for the nes console ('{r1.Title}')");
        Check(Math.Abs(r1.Bpm - 150) < 0.5 && r1.FramesPerRow == 6, F($"gamemusic nsf: tempo 150 bpm, speed 6 frames per row (got {r1.Bpm} bpm, speed {r1.FramesPerRow})"));
        Check(r1.LoopBars == 4, F($"gamemusic nsf: the 4-bar loop is found and one pass kept (loop {r1.LoopBars} bars)"));
        Check(lead.SequenceEqual(GmMelody), $"gamemusic nsf: pulse 1 has the melody, note for note ({lead.Count} notes)");
        var leadNotes = nsf.Channels.First(c => c.Name == "Pulse 1").Notes.OrderBy(n => n.Step).ToList();
        bool grid = leadNotes.Select((n, i) => n.Step == i * nsf.StepsPerBeat / 2 && n.Length == nsf.StepsPerBeat / 2).All(x => x);
        Check(grid, "gamemusic nsf: notes start every 8th note and last an 8th");
        var bass = Melody(nsf, "Triangle");
        Check(bass.Count == 32 && bass.Zip(GmMelody).All(p => p.First == p.Second - 24), "gamemusic nsf: the triangle plays the bass line two octaves down");
        int hits = nsf.Channels.Where(c => c.Name is "Noise" or "DPCM").Sum(c => c.Notes.Count);
        Check(hits == 16, $"gamemusic nsf: 16 noise drum hits ({hits})");

        // ---- NSF -> studio console (any console works)
        var nsfStudio = GameMusicImport.Import(BuildTestNsf(), "test", new GameMusicOptions { ConsoleId = "studio" }, out var r1b);
        Check(r1b.Console == "studio" && nsfStudio.Channels.Any(c => c.Notes.Select(n => n.Pitch).Order().SequenceEqual(GmMelody.Order())),
              "gamemusic nsf: imports onto the studio console as well");
        var noCut = GameMusicImport.Import(BuildTestNsf(), "test", new GameMusicOptions { CutLoop = false, Seconds = 20 }, out var r1c);
        Check(r1c.LoopBars == null && Melody(noCut, "Pulse 1").Count == 100, $"gamemusic nsf: cutLoop off keeps every pass ({Melody(noCut, "Pulse 1").Count} notes in 20 s)");

        // ---- SPC -> snes
        var spc = GameMusicImport.Import(BuildTestSpc(), "test", new GameMusicOptions { Seconds = 30 }, out var r2);
        var spcLead = Melody(spc, "Channel 1");
        Check(r2.Format == "SPC" && r2.Console == "snes", "gamemusic spc: read as SPC for the snes console");
        Check(Math.Abs(r2.Bpm - 120) < 0.5, F($"gamemusic spc: tempo 120 bpm (got {r2.Bpm})"));
        Check(spcLead.SequenceEqual(GmMelody), $"gamemusic spc: the sample's pitch is measured and voice 1 has the melody ({spcLead.Count} notes{(spcLead.Count > 0 ? ", first " + spcLead[0] : "")})");
        int spcDrums = spc.Channels.Where(c => c.Name != "Channel 1").Sum(c => c.Notes.Count);
        Check(spcDrums == 8 && r2.LoopBars == 4, F($"gamemusic spc: the noise sample is a drum (8 hits: {spcDrums}) and the loop is 4 bars ({r2.LoopBars})"));

        // ---- VGM -> genesis
        var vgmBytes = BuildTestVgm();
        var vgm = GameMusicImport.Import(vgmBytes, "test", null, out var r3);
        Check(r3.Format == "VGM" && r3.Console == "genesis" && r3.Chips.Contains("YM2612") && r3.Chips.Contains("SN76489"), $"gamemusic vgm: YM2612 + SN76489 log for the genesis console ({r3.Chips})");
        Check(Math.Abs(r3.Bpm - 120) < 0.5 && r3.LoopBars == 4, F($"gamemusic vgm: tempo 120 bpm and the 4-bar loop (got {r3.Bpm}, loop {r3.LoopBars})"));
        Check(Melody(vgm, "FM 1").SequenceEqual(GmMelody), $"gamemusic vgm: FM 1 has the melody ({Melody(vgm, "FM 1").Count} notes)");
        var psg = Melody(vgm, "PSG 1");
        Check(psg.Count == 32 && psg.Zip(GmMelody).All(p => p.First == p.Second - 12), "gamemusic vgm: PSG 1 plays the melody an octave down");
        Check(vgm.Channels.First(c => c.Name == "PSG Noise").Notes.Count == 16, "gamemusic vgm: the PSG noise hits are drums");
        using (var ms = new MemoryStream())
        {
            using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Fastest, true)) gz.Write(vgmBytes);
            var vgz = GameMusicImport.Import(ms.ToArray(), "test", null, out _);
            Check(Melody(vgz, "FM 1").SequenceEqual(GmMelody), "gamemusic vgz: the gzip-compressed form reads the same");
        }

        // ---- songs are valid, play, and survive a save
        foreach (var (name, s) in new[] { ("nsf", nsf), ("spc", spc), ("vgm", vgm), ("studio", nsfStudio) })
        {
            var con = Consoles.Find(s.ConsoleId)!;
            var round = ProjectIO.FromJson(ProjectIO.ToJson(s));
            var audio = Renderer.Render(s, con, 0, -1, 0.5);
            Check(ProjectIO.FindProblem(s) == null && round.Channels.Sum(c => c.Notes.Count) == s.Channels.Sum(c => c.Notes.Count) && audio.All(float.IsFinite) && audio.Any(x => Math.Abs(x) > 0.01),
                  $"gamemusic {name}: the song is valid, saves and renders");
        }

        // ---- the NES decoder on habits of real drivers (writes made here, one list per case)
        static List<RegWrite> Seq(params (int Frame, int Addr, int Val)[] w) => w.Select(x => new RegWrite(x.Frame / 60.0, x.Addr, x.Val)).ToList();
        static List<FoundNote> Pulse(List<RegWrite> w) =>
            NesApu.Decode(Seq((0, 0x4015, 0x0F)).Concat(w).OrderBy(x => x.Time).ToList(), 60, NesApu.NtscClock, 3, false).Tracker.Notes.Where(n => n.Part == 0).ToList();
        int a4 = (int)Math.Round(NesApu.NtscClock / (16 * 440.0)) - 1;
        var vib = new List<(int, int, int)> { (0, 0x4000, 0xBF), (0, 0x4002, a4 & 0xFF), (0, 0x4003, 0x08 | a4 >> 8) };
        for (int fr = 2; fr < 60; fr += 2) vib.Add((fr, 0x4002, (a4 + (fr % 4 == 0 ? 2 : -2)) & 0xFF));
        vib.Add((60, 0x4000, 0xB0));
        var vibNotes = Pulse(Seq(vib.ToArray()));
        Check(vibNotes.Count == 1 && vibNotes[0].Pitch == 69, $"gamemusic nes: vibrato stays one note ({vibNotes.Count} notes)");

        var fade = new List<(int, int, int)> { (0, 0x4002, a4 & 0xFF), (0, 0x4003, 0x08 | a4 >> 8) };
        for (int fr = 0; fr < 16; fr++) fade.Add((fr, 0x4000, 0xB0 | (15 - fr)));
        fade.Add((20, 0x4000, 0xBF)); fade.Add((20, 0x4003, 0x08 | a4 >> 8));
        for (int fr = 21; fr < 36; fr++) fade.Add((fr, 0x4000, 0xB0 | (36 - fr)));
        fade.Add((36, 0x4000, 0xB0));
        var fadeNotes = Pulse(Seq(fade.ToArray()));
        Check(fadeNotes.Count == 2 && Math.Abs(fadeNotes[0].End - 15 / 60.0) < 0.02, F($"gamemusic nes: a software fade ends the note; the same pitch again is a new note ({fadeNotes.Count} notes, first ends {fadeNotes.FirstOrDefault()?.End:0.000} s)"));

        var again = Pulse(Seq((0, 0x4000, 0xBF), (0, 0x4002, a4 & 0xFF), (0, 0x4003, 0x08 | a4 >> 8), (10, 0x4000, 0xB3), (20, 0x4000, 0xBF), (30, 0x4000, 0xB0)));
        Check(again.Count == 2, $"gamemusic nes: a volume re-attack without a restart is a new note ({again.Count} notes)");

        var everyFrame = new List<(int, int, int)> { (0, 0x4000, 0xBF), (0, 0x4002, a4 & 0xFF) };
        for (int fr = 0; fr < 40; fr++) everyFrame.Add((fr, 0x4003, 0x08 | a4 >> 8));
        everyFrame.Add((40, 0x4000, 0xB0));
        var ef = Pulse(Seq(everyFrame.ToArray()));
        Check(ef.Count == 1 && ef[0].End - ef[0].Start > 0.6, $"gamemusic nes: a driver rewriting the period every frame plays one long note ({ef.Count} notes)");

        var hw = Pulse(Seq((0, 0x4000, 0x81), (0, 0x4002, a4 & 0xFF), (0, 0x4003, 0x08 | a4 >> 8)));
        Check(hw.Count == 1 && hw[0].End < 0.6, F($"gamemusic nes: the hardware envelope decays and ends the note ({hw.FirstOrDefault()?.End:0.00} s)"));

        // ---- tempo finder on a swung / jittered rhythm and on a tempo that is not a whole number of frames
        var rng = new Random(3);
        var jitter = Enumerable.Range(0, 200).Select(i => i * 0.1 + (rng.NextDouble() - 0.5) * 0.006).ToList();
        var tg = TempoFinder.Guess(jitter);
        Check(Math.Abs(tg.Bpm - 150) < 0.5 && tg.Fit > 0.95, F($"gamemusic tempo: 150 bpm through timing jitter (got {tg.Bpm:0.##}, fit {tg.Fit:0.00})"));
        var odd = Enumerable.Range(0, 300).Where(i => i % 3 != 1).Select(i => i * 60 / 137.0 / 4).ToList();
        var tg2 = TempoFinder.Guess(odd);
        Check(Math.Abs(tg2.Bpm - 137) < 0.3, F($"gamemusic tempo: 137 bpm with gaps in the rhythm (got {tg2.Bpm:0.##})"));

        // ---- bad input gives readable errors
        string Err(Action a) { try { a(); return ""; } catch (Exception e) when (e is InvalidDataException or ArgumentException) { return e.Message; } }
        Check(Err(() => GameMusicImport.Import(new byte[100], "x", null, out _)).Contains("Not a game music file"), "gamemusic: an unknown file is refused with a readable message");
        Check(Err(() => GameMusicImport.Import(BuildTestNsf()[..0x70], "x", null, out _)).Length > 0, "gamemusic: a truncated NSF is refused");
        Check(Err(() => GameMusicImport.Import(BuildTestNsf(), "x", new GameMusicOptions { Track = 5 }, out _)).Contains("track 5"), "gamemusic: a track number beyond the file is refused");
    }
}
