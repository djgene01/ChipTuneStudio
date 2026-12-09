using System.IO.Compression;
using System.Text;

namespace ChipTuneStudio.Core.GameMusic;

/// <summary>
/// VGM / VGZ (Video Game Music) logs: the register writes of a game's sound chips with exact timing. Decoded chips:
/// YM2612 (Mega Drive / Genesis FM, including DAC drum samples), SN76489 (Master System / Game Gear / Genesis PSG),
/// YM2151 (arcade boards, Sharp X68000) and the NES APU.
/// </summary>
public sealed class VgmFile
{
    public const int SampleRate = 44100;
    public byte[] Data { get; private init; } = Array.Empty<byte>();
    public int Version { get; private init; }
    public int Sn76489Clock { get; private init; }
    public int Ym2612Clock { get; private init; }
    public int Ym2151Clock { get; private init; }
    public int NesClock { get; private init; }
    public int Ym2413Clock { get; private init; }
    /// <summary>Other chips the log uses that are not decoded.</summary>
    public List<string> OtherChips { get; } = new();
    public long TotalSamples { get; private init; }
    public int DataOffset { get; private init; }
    public string Title { get; private set; } = "";
    public string Game { get; private set; } = "";
    public string System { get; private set; } = "";
    public string Author { get; private set; } = "";

    public double Seconds => TotalSamples / (double)SampleRate;

    public static VgmFile Load(string path) => Read(File.ReadAllBytes(path));

    public static VgmFile Read(byte[] d)
    {
        if (d.Length >= 2 && d[0] == 0x1F && d[1] == 0x8B)
        {
            // .vgz: gzip-compressed (a limit keeps a hostile file from expanding without end)
            using var gz = new GZipStream(new MemoryStream(d), CompressionMode.Decompress);
            using var ms = new MemoryStream();
            var buf = new byte[81920];
            int n;
            while ((n = gz.Read(buf, 0, buf.Length)) > 0)
            {
                ms.Write(buf, 0, n);
                if (ms.Length > 256L << 20) throw new InvalidDataException("The VGZ file expands to more than 256 MB");
            }
            d = ms.ToArray();
        }
        if (d.Length < 0x40 || d[0] != 'V' || d[1] != 'g' || d[2] != 'm' || d[3] != ' ')
            throw new InvalidDataException("Not a VGM file (it does not start with 'Vgm ')");
        int U32(int at) => at + 4 <= d.Length ? BitConverter.ToInt32(d, at) : 0;
        int version = U32(8);
        int dataOffset = version >= 0x150 && U32(0x34) != 0 ? 0x34 + U32(0x34) : 0x40;
        int Header(int at) => at + 4 <= dataOffset ? U32(at) & 0x3FFFFFFF : 0; // top bits are flags (dual chip, variants)
        int ym2413 = Header(0x10);
        var f = new VgmFile
        {
            Data = d, Version = version, Sn76489Clock = Header(0x0C), Ym2413Clock = ym2413,
            // before version 1.10 the YM2612 / YM2151 clocks shared the YM2413 field
            Ym2612Clock = version >= 0x110 ? Header(0x2C) : ym2413,
            Ym2151Clock = version >= 0x110 ? Header(0x30) : 0,
            NesClock = Header(0x84), TotalSamples = (uint)U32(0x18), DataOffset = dataOffset,
        };
        if (version >= 0x110 && ym2413 != 0) f.OtherChips.Add("YM2413 (OPLL)");
        (int At, string Name)[] others =
        {
            (0x38, "Sega PCM"), (0x40, "RF5C68"), (0x44, "YM2203"), (0x48, "YM2608"), (0x4C, "YM2610"), (0x50, "YM3812 (OPL2)"),
            (0x54, "YM3526"), (0x58, "Y8950"), (0x5C, "YMF262 (OPL3)"), (0x60, "YMF278B"), (0x64, "YMF271"), (0x68, "YMZ280B"),
            (0x6C, "RF5C164"), (0x74, "AY-3-8910"), (0x80, "Game Boy DMG"), (0x88, "MultiPCM"), (0x8C, "uPD7759"), (0x90, "OKIM6258"),
            (0x98, "OKIM6295"), (0x9C, "K051649"), (0xA0, "K054539"), (0xA4, "HuC6280"), (0xA8, "C140"), (0xAC, "K053260"),
            (0xB0, "Pokey"), (0xB4, "QSound"),
        };
        foreach (var (at, name) in others) if (Header(at) != 0) f.OtherChips.Add(name);
        f.ReadGd3(U32(0x14) is int g and > 0 ? 0x14 + g : 0);
        return f;
    }

    void ReadGd3(int at)
    {
        var d = Data;
        if (at <= 0 || at + 12 > d.Length || d[at] != 'G' || d[at + 1] != 'd' || d[at + 2] != '3') return;
        int pos = at + 12, end = Math.Min(d.Length, pos + BitConverter.ToInt32(d, at + 8));
        var fields = new List<string>();
        var sb = new StringBuilder();
        while (pos + 1 < end && fields.Count < 11)
        {
            char c = (char)(d[pos] | (d[pos + 1] << 8));
            pos += 2;
            if (c == '\0') { fields.Add(sb.ToString().Trim()); sb.Clear(); } else sb.Append(c);
        }
        string F(int i) => i < fields.Count ? fields[i] : "";
        Title = F(0); Game = F(2); System = F(4); Author = F(6);
    }
}

public static class VgmDecoder
{
    static readonly int[] DrumKeys = { 36, 38, 42, 46, 49, 45, 48, 39, 51, 50, 41, 56, 54, 75 };

    public sealed class Result
    {
        public NoteTracker Tracker { get; } = new();
        /// <summary>"genesis", "sms", "x68000" or "nes": the console that matches the chips best.</summary>
        public string Console { get; set; } = "genesis";
        public double Seconds { get; set; }
        public List<string> Warnings { get; } = new();
    }

    sealed class FmChannel { public int Fnum, Block, Latch, Algo; public bool On, Trigger; public int[] Tl = new int[4]; }

    /// <summary>Decode the log (once through; the loop is not repeated). maxSeconds 0 = the whole log.</summary>
    public static Result Decode(VgmFile f, double maxSeconds = 0)
    {
        var res = new Result();
        var tr = res.Tracker;
        var d = f.Data;
        bool hasFm = f.Ym2612Clock > 0, hasPsg = f.Sn76489Clock > 0, hasOpm = f.Ym2151Clock > 0, hasNes = f.NesClock > 0;
        res.Console = hasFm ? "genesis" : hasOpm ? "x68000" : hasNes ? "nes" : "sms";
        if (f.OtherChips.Count > 0) res.Warnings.Add("this log also uses chips the importer does not read: " + string.Join(", ", f.OtherChips));

        // ---- parts
        var fmPart = new int[6]; var fm = new FmChannel[6];
        for (int i = 0; i < 6; i++) { fm[i] = new FmChannel(); fmPart[i] = hasFm ? tr.AddPart($"FM {i + 1}", 81) : -1; }
        var opmPart = new int[8]; var opm = new FmChannel[8];
        for (int i = 0; i < 8; i++) { opm[i] = new FmChannel(); opmPart[i] = hasOpm ? tr.AddPart($"FM {i + 1}", 81) : -1; }
        bool smsNames = !hasFm;
        var psgPart = new int[3];
        for (int i = 0; i < 3; i++) psgPart[i] = hasPsg ? tr.AddPart(smsNames ? $"Square {i + 1}" : $"PSG {i + 1}", 80) : -1;
        int psgNoise = hasPsg ? tr.AddPart(smsNames ? "Noise" : "PSG Noise", 0, drums: true) : -1;
        int dacPart = hasFm ? tr.AddPart("DAC drums", 0, drums: true) : -1;
        int opmDrums = -1;

        // ---- chip state
        double fmClock = f.Ym2612Clock > 0 ? f.Ym2612Clock : 7670453;
        double opmClock = f.Ym2151Clock > 0 ? f.Ym2151Clock : 3579545;
        double psgClock = f.Sn76489Clock > 0 ? f.Sn76489Clock & 0x3FFFFFFF : 3579545;
        bool dacOn = false;
        int[] psgTone = new int[3], psgAtt = { 15, 15, 15, 15 };
        int psgNoiseCtrl = 0, latchCh = 0, latchType = 0, psgNoiseLastAtt = 15;
        bool psgNoiseTrig = false;
        var dacIds = new Dictionary<long, int>();
        var nesWrites = new List<RegWrite>();
        bool dacUsed = false, dacHits = false;
        var opmKc = new int[8]; var opmKf = new int[8];

        static int CarrierMaskOpn(int algo) => algo switch { <= 3 => 0b1000, 4 => 0b1010, 5 or 6 => 0b1110, _ => 0b1111 };
        static int FmVel(FmChannel c, int mask)
        {
            int tl = 127;
            for (int op = 0; op < 4; op++) if ((mask >> op & 1) != 0) tl = Math.Min(tl, c.Tl[op]);
            // 0.75 dB per step; 40 dB down is quiet
            return Math.Clamp((int)Math.Round(127 - tl * 0.75 * 127 / 48), 0, 127);
        }
        void DacHit(long id, double time)
        {
            dacHits = true;
            if (!dacIds.TryGetValue(id, out int key)) dacIds[id] = key = DrumKeys[Math.Min(dacIds.Count, DrumKeys.Length - 1)];
            if (dacPart >= 0) tr.Hit(dacPart, time, key, 110);
        }

        double limit = maxSeconds > 0 ? maxSeconds : double.MaxValue;
        long sample = 0;
        double time = 0;
        int pos = f.DataOffset;
        void Sample()
        {
            // the state of every channel at this moment
            for (int i = 0; i < 6 && hasFm; i++)
            {
                var c = fm[i];
                if (i == 5 && dacOn) { tr.Update(fmPart[i], time, double.NaN, 0, false); continue; }
                double hz = c.Fnum * fmClock / 144.0 / (1 << (21 - c.Block));
                tr.Update(fmPart[i], time, NoteTracker.MidiOf(hz), c.On ? Math.Max(1, FmVel(c, CarrierMaskOpn(c.Algo))) : 0, c.Trigger);
                c.Trigger = false;
            }
            for (int i = 0; i < 8 && hasOpm; i++)
            {
                var c = opm[i];
                int oct = (opmKc[i] >> 4) & 7, code = opmKc[i] & 15;
                int idx = code switch { < 3 => code, < 7 => code - 1, < 11 => code - 2, _ => code - 3 };
                double midi = 13 + 12 * oct + idx + opmKf[i] / 64.0 + 12 * Math.Log2(opmClock / 3579545);
                int mask = c.Algo switch { <= 3 => 0b1000, 4 => 0b1100, 5 or 6 => 0b1110, _ => 0b1111 }; // M1, M2, C1, C2
                tr.Update(opmPart[i], time, midi, c.On ? Math.Max(1, FmVel(c, mask)) : 0, c.Trigger);
                c.Trigger = false;
            }
            for (int i = 0; i < 3 && hasPsg; i++)
            {
                int n = psgTone[i];
                double hz = n > 1 ? psgClock / (32.0 * n) : double.NaN;
                tr.Update(psgPart[i], time, NoteTracker.MidiOf(hz), psgAtt[i] >= 15 ? 0 : 127 * (15 - psgAtt[i]) / 15, false);
            }
            if (hasPsg)
            {
                int att = psgAtt[3];
                if (att < 15 && (psgNoiseLastAtt >= 15 || att < psgNoiseLastAtt - 2 || psgNoiseTrig))
                {
                    int rate = psgNoiseCtrl & 3;
                    int key = rate switch { 0 => 42, 1 => 38, 2 => 36, _ => psgTone[2] is > 0 and < 64 ? 42 : 36 };
                    tr.Hit(psgNoise, time, key, 127 * (15 - att) / 15);
                }
                psgNoiseLastAtt = att; psgNoiseTrig = false;
            }
        }

        while (pos < d.Length && time < limit)
        {
            int cmd = d[pos];
            int Arg(int i) => pos + i < d.Length ? d[pos + i] : 0;
            long wait = 0;
            int len;
            switch (cmd)
            {
                case 0x66: pos = d.Length; continue;
                case 0x61: wait = Arg(1) | (Arg(2) << 8); len = 3; break;
                case 0x62: wait = 735; len = 1; break;
                case 0x63: wait = 882; len = 1; break;
                case >= 0x70 and <= 0x7F: wait = (cmd & 15) + 1; len = 1; break;
                case >= 0x80 and <= 0x8F: wait = cmd & 15; len = 1; dacUsed = true; break;
                case 0x67:
                {
                    int size = (Arg(3) | (Arg(4) << 8) | (Arg(5) << 16) | (Arg(6) << 24)) & 0x7FFFFFFF;
                    len = 7 + size;
                    break;
                }
                case 0x68: len = 12; break;
                case 0x50:
                {
                    int v = Arg(1);
                    if ((v & 0x80) != 0)
                    {
                        latchCh = (v >> 5) & 3; latchType = (v >> 4) & 1;
                        if (latchType == 1) psgAtt[latchCh] = v & 15;
                        else if (latchCh < 3) psgTone[latchCh] = (psgTone[latchCh] & 0x3F0) | (v & 15);
                        else { psgNoiseCtrl = v & 7; psgNoiseTrig = true; }
                    }
                    else if (latchType == 1) psgAtt[latchCh] = v & 15;
                    else if (latchCh < 3) psgTone[latchCh] = (psgTone[latchCh] & 15) | ((v & 0x3F) << 4);
                    else { psgNoiseCtrl = v & 7; psgNoiseTrig = true; }
                    len = 2;
                    break;
                }
                case 0x52 or 0x53:
                {
                    int reg = Arg(1), v = Arg(2), port = cmd - 0x52;
                    len = 3;
                    if (port == 0 && reg == 0x28)
                    {
                        int code = v & 7;
                        if (code is 3 or 7) break;
                        var c = fm[code >= 4 ? code - 1 : code];
                        bool on = (v & 0xF0) != 0;
                        if (on) c.Trigger = true;
                        c.On = on;
                    }
                    else if (port == 0 && reg == 0x2B) dacOn = (v & 0x80) != 0;
                    else if (reg >= 0x30 && (reg & 3) != 3)
                    {
                        var c = fm[port * 3 + (reg & 3)];
                        if (reg is >= 0x40 and < 0x50)
                        {
                            int slot = (reg >> 2) & 3;           // register order: op1, op3, op2, op4
                            int op = slot switch { 0 => 0, 1 => 2, 2 => 1, _ => 3 };
                            c.Tl[op] = v & 0x7F;
                        }
                        else if (reg is >= 0xA4 and <= 0xA6) c.Latch = v;
                        else if (reg is >= 0xA0 and <= 0xA2) { c.Fnum = ((c.Latch & 7) << 8) | v; c.Block = (c.Latch >> 3) & 7; }
                        else if (reg is >= 0xB0 and <= 0xB2) c.Algo = v & 7;
                    }
                    break;
                }
                case 0x54:
                {
                    int reg = Arg(1), v = Arg(2);
                    len = 3;
                    if (reg == 0x08) { var c = opm[v & 7]; bool on = (v & 0x78) != 0; if (on) c.Trigger = true; c.On = on; }
                    else if (reg is >= 0x20 and < 0x28) opm[reg & 7].Algo = v & 7;
                    else if (reg is >= 0x28 and < 0x30) opmKc[reg & 7] = v & 0x7F;
                    else if (reg is >= 0x30 and < 0x38) opmKf[reg & 7] = v >> 2;
                    else if (reg is >= 0x60 and < 0x80) opm[reg & 7].Tl[(reg - 0x60) >> 3] = v & 0x7F; // M1, M2, C1, C2
                    break;
                }
                case 0xB4:
                {
                    int reg = Arg(1), v = Arg(2);
                    if (reg < 0x20) nesWrites.Add(new RegWrite(time, 0x4000 + reg, v));
                    len = 3;
                    break;
                }
                case 0xE0:
                {
                    long off = (uint)(Arg(1) | (Arg(2) << 8) | (Arg(3) << 16) | (Arg(4) << 24));
                    if (dacOn) DacHit(off, time);
                    len = 5;
                    break;
                }
                case 0x90 or 0x91: len = 5; break;
                case 0x92: len = 6; break;
                case 0x93:
                {
                    long off = (uint)(Arg(2) | (Arg(3) << 8) | (Arg(4) << 16) | (Arg(5) << 24));
                    DacHit(off, time); len = 11; break;
                }
                case 0x94: len = 2; break;
                case 0x95: DacHit(0x1_0000_0000L + (Arg(2) | (Arg(3) << 8)), time); len = 5; break;
                case 0x4F: len = 2; break;
                case >= 0x30 and <= 0x3F: len = 2; break;
                case >= 0x40 and <= 0x4E: len = 3; break;
                case >= 0x51 and <= 0x5F: len = 3; break;
                case >= 0xA0 and <= 0xBF: len = 3; break;
                case >= 0xC0 and <= 0xDF: len = 4; break;
                case >= 0xE1 and <= 0xFF: len = 5; break;
                default: len = 1; break;
            }
            pos += len;
            if (wait > 0)
            {
                Sample();
                sample += wait;
                time = sample / (double)VgmFile.SampleRate;
            }
        }
        Sample();
        res.Seconds = time;
        if (nesWrites.Count > 0)
        {
            var nes = NesApu.Decode(nesWrites, 60, f.NesClock, time + 0.1, false);
            int baseIndex = tr.Parts.Count;
            foreach (var p in nes.Tracker.Parts) tr.Parts.Add(p);
            foreach (var n in nes.Tracker.Notes) { n.Part += baseIndex; tr.Notes.Add(n); }
        }
        if (dacUsed && !dacHits) res.Warnings.Add("the FM 6 drum samples (DAC) are streamed in a way that hides where each hit starts, so those drums were not imported");
        if (dacIds.Count > 0) res.Warnings.Add($"{dacIds.Count} different DAC drum samples became drum keys in the order they first play (kick, snare, hat, open hat, crash, ...): check by ear and swap them if needed");
        tr.Finish(time);
        return res;
    }
}
