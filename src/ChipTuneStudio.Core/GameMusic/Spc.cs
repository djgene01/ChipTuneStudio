using System.Text;

namespace ChipTuneStudio.Core.GameMusic;

/// <summary>
/// An .spc file: a snapshot of the SNES sound unit (SPC700 registers, 64 KB RAM, 128 DSP registers) plus the ID666 tag.
/// </summary>
public sealed class SpcFile
{
    const string Signature = "SNES-SPC700 Sound File Data";

    public string Title { get; private set; } = "";
    public string Game { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public string Dumper { get; private set; } = "";
    public string Comment { get; private set; } = "";
    public int? LengthSeconds { get; private set; }
    public int? FadeMs { get; private set; }

    public ushort PC { get; private set; }
    public byte A { get; private set; }
    public byte X { get; private set; }
    public byte Y { get; private set; }
    public byte Psw { get; private set; }
    public byte SP { get; private set; }

    /// <summary>The 64 KB of APU RAM.</summary>
    public byte[] Ram { get; } = new byte[0x10000];
    /// <summary>The 128 DSP registers.</summary>
    public byte[] Dsp { get; } = new byte[128];
    /// <summary>The 64 bytes of RAM hidden under the IPL ROM at $FFC0, when the file has them.</summary>
    public byte[]? ExtraRam { get; private set; }

    SpcFile() { }

    public static SpcFile Load(string path) => Read(File.ReadAllBytes(path));

    public static SpcFile Read(byte[] data)
    {
        if (data.Length < Signature.Length || Encoding.ASCII.GetString(data, 0, Signature.Length) != Signature)
            throw new InvalidDataException($"Not an SPC file (it does not start with '{Signature}')");
        if (data.Length < 0x10180)
            throw new InvalidDataException($"The SPC file is truncated: it has {data.Length} bytes, but the RAM and DSP registers need {0x10180}");

        var f = new SpcFile
        {
            PC = (ushort)(data[0x25] | data[0x26] << 8),
            A = data[0x27], X = data[0x28], Y = data[0x29], Psw = data[0x2A], SP = data[0x2B],
        };
        Array.Copy(data, 0x100, f.Ram, 0, 0x10000);
        Array.Copy(data, 0x10100, f.Dsp, 0, 128);
        if (data.Length >= 0x10200) f.ExtraRam = data[0x101C0..0x10200];
        if (data[0x23] == 26) f.ReadId666(data);
        return f;
    }

    void ReadId666(byte[] d)
    {
        Title = Text(d, 0x2E, 32);
        Game = Text(d, 0x4E, 32);
        Dumper = Text(d, 0x6E, 16);
        Comment = Text(d, 0x7E, 32);

        // Text tags hold ASCII digits (or NUL) in the length and fade fields; binary tags hold raw numbers and
        // their artist name starts one byte earlier, at 0xB0.
        bool text = true;
        for (int i = 0xA9; i <= 0xB0; i++)
            if (d[i] != 0 && (d[i] < '0' || d[i] > '9')) { text = false; break; }

        int seconds, fade;
        if (text)
        {
            seconds = Number(d, 0xA9, 3);
            fade = Number(d, 0xAC, 5);
            Artist = Text(d, 0xB1, 32);
        }
        else
        {
            seconds = d[0xA9] | d[0xAA] << 8 | d[0xAB] << 16;
            fade = d[0xAC] | d[0xAD] << 8 | d[0xAE] << 16 | d[0xAF] << 24;
            Artist = Text(d, 0xB0, 32);
        }
        LengthSeconds = seconds > 0 ? seconds : null;
        FadeMs = fade > 0 ? fade : null;
    }

    static string Text(byte[] d, int offset, int length)
    {
        int n = 0;
        while (n < length && d[offset + n] != 0) n++;
        return Encoding.Latin1.GetString(d, offset, n).Trim();
    }

    static int Number(byte[] d, int offset, int length)
    {
        int v = 0;
        for (int i = 0; i < length && d[offset + i] != 0; i++) v = v * 10 + (d[offset + i] - '0');
        return v;
    }
}

/// <summary>
/// Runs the sound program of an .spc snapshot and logs every write to the S-DSP registers. The DSP itself is not
/// emulated (no audio); only the bits the CPU can observe (timers, ports, ENVX/OUTX/ENDX) are approximated.
/// </summary>
public sealed class SpcPlayer
{
    const int CpuHz = 1_024_000;
    const long MaxCycles = 20L * 60 * CpuHz;

    static readonly byte[] IplRom =
    {
        0xCD, 0xEF, 0xBD, 0xE8, 0x00, 0xC6, 0x1D, 0xD0, 0xFC, 0x8F, 0xAA, 0xF4, 0x8F, 0xBB, 0xF5, 0x78,
        0xCC, 0xF4, 0xD0, 0xFB, 0x2F, 0x19, 0xEB, 0xF4, 0xD0, 0xFC, 0x7E, 0xF4, 0xD0, 0x0B, 0xE4, 0xF5,
        0xCB, 0xF4, 0xD7, 0x00, 0xFC, 0xD0, 0xF3, 0xAB, 0x01, 0x10, 0xEF, 0x7E, 0xF4, 0x10, 0xEB, 0xBA,
        0xF6, 0xDA, 0x00, 0xBA, 0xF4, 0xC4, 0xF4, 0xDD, 0x5D, 0xD0, 0xDB, 0x1F, 0x00, 0x00, 0xC0, 0xFF,
    };
    static readonly int[] TimerPeriod = { 128, 128, 16 };

    readonly Spc700 cpu;
    readonly byte[] inPorts = new byte[4];
    readonly int[] timerTarget = new int[3], timerStage = new int[3], timerCounter = new int[3], timerDivider = new int[3];
    readonly long[] voiceEnd = new long[8];
    int control, dspAddress, voicesOn;
    long cycles;
    List<RegWrite> log = new();

    /// <summary>The live APU RAM.</summary>
    public byte[] Ram { get; } = new byte[0x10000];
    /// <summary>The DSP registers as they were in the snapshot.</summary>
    public byte[] InitialDsp { get; }
    /// <summary>The DSP registers now.</summary>
    public byte[] Dsp { get; } = new byte[128];
    /// <summary>Set when emulation had to stop early.</summary>
    public string? Problem { get; private set; }
    /// <summary>Seconds of CPU time run so far.</summary>
    public double Time => cycles / (double)CpuHz;

    public SpcPlayer(SpcFile file)
    {
        file.Ram.CopyTo(Ram, 0);
        // Some dumps store the IPL ROM in the RAM image; the real RAM underneath is then in the extra-RAM block.
        if (file.ExtraRam != null && Ram.AsSpan(0xFFC0).SequenceEqual(IplRom)) file.ExtraRam.CopyTo(Ram, 0xFFC0);
        file.Dsp.CopyTo(Dsp, 0);
        InitialDsp = (byte[])file.Dsp.Clone();

        control = Ram[0xF1];
        dspAddress = Ram[0xF2];
        for (int i = 0; i < 4; i++) inPorts[i] = Ram[0xF4 + i];
        for (int t = 0; t < 3; t++)
        {
            timerTarget[t] = Ram[0xFA + t];
            timerCounter[t] = Ram[0xFD + t] & 15;
        }
        for (int v = 0; v < 8; v++)
        {
            voiceEnd[v] = long.MaxValue;
            if (Dsp[v << 4 | 8] != 0) voicesOn |= 1 << v;
        }
        voicesOn &= ~Dsp[0x5C];

        cpu = new Spc700(Read, Write) { PC = file.PC, A = file.A, X = file.X, Y = file.Y, SP = file.SP, PSW = file.Psw };
    }

    /// <summary>Runs the given amount of CPU time and returns the DSP writes made in it (times from the start of the song).</summary>
    public List<RegWrite> Run(double seconds)
    {
        log = new List<RegWrite>();
        long end = Math.Min(MaxCycles, cycles + (long)(Math.Max(0, seconds) * CpuHz));
        while (cycles < end)
        {
            if (cpu.Halted) { Problem ??= "the sound program stopped"; break; }
            int n = cpu.Step();
            cycles += n;
            for (int t = 0; t < 3; t++)
            {
                timerDivider[t] += n;
                while (timerDivider[t] >= TimerPeriod[t])
                {
                    timerDivider[t] -= TimerPeriod[t];
                    if ((control >> t & 1) == 0) continue;
                    timerStage[t] = (timerStage[t] + 1) & 0xFF;
                    if (timerStage[t] == timerTarget[t])   // a target of 0 means 256
                    {
                        timerStage[t] = 0;
                        timerCounter[t] = (timerCounter[t] + 1) & 15;
                    }
                }
            }
        }
        return log;
    }

    byte Read(int a)
    {
        if (a >= 0xF0 && a <= 0xFF)
        {
            switch (a)
            {
                case 0xF2: return (byte)dspAddress;
                case 0xF3: return ReadDsp(dspAddress & 0x7F);
                case >= 0xF4 and <= 0xF7: return inPorts[a - 0xF4];
                case 0xF8 or 0xF9: return Ram[a];
                case >= 0xFD:
                    {
                        int t = a - 0xFD, v = timerCounter[t];
                        timerCounter[t] = 0;
                        return (byte)v;
                    }
                default: return 0;   // $F0, $F1, $FA-$FC are write-only
            }
        }
        if (a >= 0xFFC0 && (control & 0x80) != 0) return IplRom[a - 0xFFC0];
        return Ram[a];
    }

    void Write(int a, byte v)
    {
        Ram[a] = v;   // writes to the I/O area and under the IPL ROM also land in RAM
        if (a < 0xF0 || a > 0xFF) return;
        switch (a)
        {
            case 0xF1:
                for (int t = 0; t < 3; t++)
                    if ((v >> t & 1) != 0 && (control >> t & 1) == 0) { timerStage[t] = 0; timerCounter[t] = 0; }
                if ((v & 0x10) != 0) inPorts[0] = inPorts[1] = 0;
                if ((v & 0x20) != 0) inPorts[2] = inPorts[3] = 0;
                control = v;
                break;
            case 0xF2: dspAddress = v; break;
            case 0xF3: WriteDsp(v); break;
            case >= 0xFA and <= 0xFC: timerTarget[a - 0xFA] = v; break;
        }
    }

    byte ReadDsp(int a)
    {
        UpdateVoices();
        int voiceBit = 1 << (a >> 4);
        return (a & 15) switch
        {
            8 => (byte)((voicesOn & voiceBit) != 0 ? 0x40 : 0),   // ENVX
            9 => (byte)((voicesOn & voiceBit) != 0 ? 0x20 : 0),   // OUTX
            _ => Dsp[a],
        };
    }

    void WriteDsp(byte v)
    {
        if (dspAddress >= 0x80) return;   // $80-$FF are read-only mirrors
        int a = dspAddress;
        log.Add(new RegWrite(cycles / (double)CpuHz, a, v));
        UpdateVoices();
        if (a == 0x7C) { Dsp[a] = 0; return; }   // any write clears ENDX
        Dsp[a] = v;
        if (a == 0x4C)
        {
            for (int i = 0; i < 8; i++)
                if ((v >> i & 1) != 0) KeyOn(i);
            voicesOn &= ~Dsp[0x5C];
        }
        else if (a == 0x5C)
        {
            voicesOn &= ~v;
            Dsp[0x7C] |= v;
        }
    }

    void KeyOn(int voice)
    {
        voicesOn |= 1 << voice;
        Dsp[0x7C] &= (byte)~(1 << voice);
        voiceEnd[voice] = long.MaxValue;

        // A non-looping sample ends after its blocks have played at the voice's pitch (32 cycles per 32 kHz sample).
        var (start, _) = Brr.DirectoryEntry(Ram, Dsp[0x5D], Dsp[voice << 4 | 4]);
        var (blocks, loops) = Brr.Scan(Ram, start, 4096);
        int pitch = (Dsp[voice << 4 | 2] | Dsp[voice << 4 | 3] << 8) & 0x3FFF;
        if (!loops && pitch > 0) voiceEnd[voice] = cycles + (long)blocks * 16 * 4096 / pitch * 32;
    }

    void UpdateVoices()
    {
        for (int v = 0; v < 8; v++)
            if ((voicesOn >> v & 1) != 0 && cycles >= voiceEnd[v])
            {
                voicesOn &= ~(1 << v);
                Dsp[0x7C] |= (byte)(1 << v);
            }
    }
}

/// <summary>Decoder for BRR, the SNES ADPCM sample format (9-byte blocks of 16 four-bit samples).</summary>
public static class Brr
{
    /// <summary>Reads sample <paramref name="srcn"/>'s start and loop addresses from the sample directory (DSP $5D = page).</summary>
    public static (int Start, int Loop) DirectoryEntry(byte[] ram, byte dirRegister, int srcn)
    {
        int a = dirRegister * 0x100 + (srcn & 0xFF) * 4;
        return (Word(ram, a), Word(ram, a + 2));
    }

    /// <summary>Decodes a sample from its directory entry. <paramref name="loopStartSample"/> is -1 when it does not loop
    /// or the loop point lies outside the sample.</summary>
    public static float[] DecodeSource(byte[] ram, byte dir, int srcn, out int loopStartSample, out bool loops)
    {
        var (start, loop) = DirectoryEntry(ram, dir, srcn);
        return Decode(ram, start, loop, 200_000, out loopStartSample, out loops);
    }

    /// <summary>
    /// Decodes the sample starting at <paramref name="start"/> up to its end block, as values in [-1, 1).
    /// <paramref name="loopStart"/> is the loop point as a sample index when the sample loops and
    /// <paramref name="loopAddress"/> (from the directory) is given and lies within it; otherwise -1.
    /// </summary>
    public static float[] Decode(byte[] ram, int start, out int loopStart, int maxSamples = 200_000, int loopAddress = -1)
        => Decode(ram, start, loopAddress, maxSamples, out loopStart, out _);

    static float[] Decode(byte[] ram, int start, int loopAddress, int maxSamples, out int loopStart, out bool loops)
    {
        var output = new List<float>();
        int p1 = 0, p2 = 0, blocks = 0, addr = start & 0xFFFF;
        loops = false;
        while (output.Count < maxSamples)
        {
            int header = ram[addr];
            int range = header >> 4, filter = header >> 2 & 3;
            for (int i = 0; i < 16 && output.Count < maxSamples; i++)
            {
                int b = ram[(addr + 1 + i / 2) & 0xFFFF];
                int s = ((i & 1) == 0 ? b >> 4 : b & 15) ^ 8;
                s -= 8;   // signed nibble
                s = range <= 12 ? (s << range) >> 1 : (s < 0 ? -2048 : 0);

                // p1/p2 hold the previous outputs, which are doubled (16-bit) values; the filters work on halves.
                int q1 = p1, q2 = p2 >> 1;
                switch (filter)
                {
                    case 1: s += (q1 >> 1) + ((-q1) >> 5); break;                          // p1 * 15/16
                    case 2: s += q1 - q2 + (q2 >> 4) + ((q1 * -3) >> 6); break;             // p1 * 61/32 - p2 * 15/16
                    case 3: s += q1 - q2 + ((q1 * -13) >> 7) + ((q2 * 3) >> 4); break;      // p1 * 115/64 - p2 * 13/16
                }
                s = (short)(Math.Clamp(s, short.MinValue, short.MaxValue) * 2);   // clip to 16 bits, then the 15-bit wrap
                p2 = p1; p1 = s;
                output.Add(s / 32768f);
            }
            blocks++;
            if ((header & 1) != 0) { loops = (header & 2) != 0; break; }
            addr = (addr + 9) & 0xFFFF;
        }

        loopStart = -1;
        if (loops && loopAddress >= 0)
        {
            int offset = loopAddress - (start & 0xFFFF);
            if (offset >= 0 && offset / 9 < blocks) loopStart = offset / 9 * 16;
        }
        return output.ToArray();
    }

    /// <summary>Counts the blocks of a sample up to its end block (capped) and says whether it loops.</summary>
    internal static (int Blocks, bool Loops) Scan(byte[] ram, int start, int maxBlocks)
    {
        int addr = start & 0xFFFF;
        for (int n = 1; n <= maxBlocks; n++)
        {
            int header = ram[addr];
            if ((header & 1) != 0) return (n, (header & 2) != 0);
            addr = (addr + 9) & 0xFFFF;
        }
        return (maxBlocks, true);   // no end found: treat as endless
    }

    static int Word(byte[] ram, int a) => ram[a & 0xFFFF] | ram[(a + 1) & 0xFFFF] << 8;
}
