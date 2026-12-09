using System.Text;

namespace ChipTuneStudio.Core.GameMusic;

/// <summary>An NSF (NES Sound Format) file: the 128-byte header plus the 6502 program data.</summary>
public sealed class NsfFile
{
    public string Title { get; private init; } = "";
    public string Artist { get; private init; } = "";
    public string Copyright { get; private init; } = "";
    public int Version { get; private init; }
    public int Songs { get; private init; }
    /// <summary>1-based, as stored in the header (clamped to 1..Songs).</summary>
    public int StartSong { get; private init; }
    public ushort LoadAddress { get; private init; }
    public ushort InitAddress { get; private init; }
    public ushort PlayAddress { get; private init; }
    public byte[] BankInit { get; private init; } = new byte[8];
    public bool Bankswitched => BankInit.Any(b => b != 0);
    public int NtscSpeedMicros { get; private init; }
    public int PalSpeedMicros { get; private init; }
    public bool IsPal { get; private init; }
    /// <summary>Expansion chips: 1=VRC6, 2=VRC7, 4=FDS, 8=MMC5, 16=Namco 163, 32=Sunsoft 5B.</summary>
    public byte Expansion { get; private init; }
    public byte[] Data { get; private init; } = [];

    public const byte Vrc6 = 1, Vrc7 = 2, Fds = 4, Mmc5 = 8, Namco163 = 16, Sunsoft5B = 32;

    public static NsfFile Load(string path) => Read(File.ReadAllBytes(path));

    public static NsfFile Read(byte[] data)
    {
        if (data.Length < 5 || data[0] != 'N' || data[1] != 'E' || data[2] != 'S' || data[3] != 'M' || data[4] != 0x1A)
            throw new InvalidDataException("Not an NSF file (it does not start with 'NESM').");
        if (data.Length < 0x80)
            throw new InvalidDataException("The NSF file is truncated (the 128-byte header is incomplete).");
        if (data.Length == 0x80)
            throw new InvalidDataException("The NSF file contains no program data.");

        int U16(int o) => data[o] | data[o + 1] << 8;
        string Str(int o) => Encoding.Latin1.GetString(data, o, 32).Split('\0')[0].Trim();

        int songs = data[6];
        if (songs == 0) throw new InvalidDataException("The NSF file says it contains no songs.");
        int load = U16(8);
        if (load < 0x6000) throw new InvalidDataException($"The NSF load address ${load:X4} is invalid (it must be $6000 or above).");

        // NSF2 stores the program length at $7D (24-bit); metadata chunks after it are ignored.
        int length = data.Length - 0x80;
        int nsf2Len = data[0x7D] | data[0x7E] << 8 | data[0x7F] << 16;
        if (data[5] >= 2 && nsf2Len > 0 && nsf2Len < length) length = nsf2Len;

        int flags = data[0x7A];
        int ntsc = U16(0x6E), pal = U16(0x78);
        return new NsfFile
        {
            Version = data[5],
            Songs = songs,
            StartSong = Math.Clamp((int)data[7], 1, songs),
            LoadAddress = (ushort)load,
            InitAddress = (ushort)U16(0x0A),
            PlayAddress = (ushort)U16(0x0C),
            Title = Str(0x0E),
            Artist = Str(0x2E),
            Copyright = Str(0x4E),
            NtscSpeedMicros = ntsc == 0 ? 16639 : ntsc,
            BankInit = data[0x70..0x78],
            PalSpeedMicros = pal == 0 ? 19997 : pal,
            IsPal = (flags & 1) != 0 && (flags & 2) == 0,
            Expansion = data[0x7B],
            Data = data[0x80..(0x80 + length)],
        };
    }
}

/// <summary>
/// Runs an NSF's INIT and PLAY routines on a 6502 and logs every write to the APU and expansion sound registers.
/// No audio is produced; the register log is the output.
/// </summary>
public sealed class NsfPlayer
{
    const int Sentinel = 0x4100;            // return address pushed for INIT/PLAY calls (open bus, never executed)
    const int InitCycleCap = 2_000_000, PlayCycleCap = 100_000;

    readonly NsfFile file;
    readonly int song;
    readonly double clock;
    readonly byte[] ram = new byte[0x800];
    readonly byte[] exRam = new byte[0x400];      // MMC5 $5C00-$5FF5
    readonly byte[][] pages = new byte[16][];     // 4 KB pages for $6000-$FFFF (index = address >> 12)
    readonly bool[] writable = new bool[16];
    readonly byte[][] banks;                      // program data split into 4 KB banks (front-padded)
    readonly Cpu6502 cpu = new();
    List<RegWrite> log = [];
    int mulA, mulB;                               // MMC5 multiplier
    double frameTime;                             // time of the current PLAY call start; -1 during INIT
    long callCycles;

    public double FrameRate { get; }
    public int Frames { get; private set; }
    public string? Problem { get; private set; }

    public NsfPlayer(NsfFile file, int song)
    {
        if (song < 0 || song >= file.Songs)
            throw new ArgumentOutOfRangeException(nameof(song), $"Song {song} does not exist (the file has {file.Songs}, numbered from 0).");
        this.file = file;
        this.song = song;
        FrameRate = 1e6 / (file.IsPal ? file.PalSpeedMicros : file.NtscSpeedMicros);
        clock = file.IsPal ? 1662607 : 1789773;

        int pad = file.LoadAddress & 0x0FFF;
        int total = pad + file.Data.Length;
        banks = new byte[(total + 0xFFF) / 0x1000][];
        for (int i = 0; i < banks.Length; i++)
        {
            banks[i] = new byte[0x1000];
            int start = i * 0x1000 - pad;              // offset into Data for this bank's first byte
            int from = Math.Max(start, 0), to = Math.Min(start + 0x1000, file.Data.Length);
            if (to > from) Array.Copy(file.Data, from, banks[i], from - start, to - from);
        }
        bool fds = (file.Expansion & NsfFile.Fds) != 0;
        for (int p = 6; p < 16; p++) { pages[p] = new byte[0x1000]; writable[p] = p < 8 || (fds && p < 0xE); }

        cpu.Read = Read;
        cpu.Write = Write;
    }

    void MapBank(int page, int bank)
    {
        if (bank < banks.Length) Array.Copy(banks[bank], pages[page], 0x1000);
        else Array.Clear(pages[page]);
    }

    byte Read(int a)
    {
        if (a < 0x2000) return ram[a & 0x7FF];
        if (a >= 0x6000) return pages[a >> 12][a & 0xFFF];
        if ((file.Expansion & NsfFile.Mmc5) != 0)
        {
            if (a == 0x5205) return (byte)(mulA * mulB);
            if (a == 0x5206) return (byte)((mulA * mulB) >> 8);
            if (a >= 0x5C00 && a <= 0x5FF5) return exRam[a - 0x5C00];
        }
        return 0; // $4015 status, Namco $4800 data, open bus: all read as 0
    }

    void Write(int a, byte v)
    {
        if (IsSoundRegister(a))
        {
            double t = frameTime < 0 ? 0 : (frameTime + callCycles / (clock / FrameRate)) / FrameRate;
            log.Add(new RegWrite(t, a, v));
        }
        if (a < 0x2000) { ram[a & 0x7FF] = v; return; }
        if (a >= 0x6000) { if (writable[a >> 12]) pages[a >> 12][a & 0xFFF] = v; return; }
        if (a >= 0x5FF8 && file.Bankswitched) { MapBank(8 + (a - 0x5FF8), v); return; }
        if (a >= 0x5FF6 && a <= 0x5FF7 && file.Bankswitched && (file.Expansion & NsfFile.Fds) != 0) { MapBank(6 + (a - 0x5FF6), v); return; }
        if ((file.Expansion & NsfFile.Mmc5) != 0)
        {
            if (a == 0x5205) mulA = v;
            else if (a == 0x5206) mulB = v;
            else if (a >= 0x5C00 && a <= 0x5FF5) exRam[a - 0x5C00] = v;
        }
    }

    bool IsSoundRegister(int a)
    {
        if (a >= 0x4000 && a <= 0x4017) return true;
        int x = file.Expansion;
        return ((x & NsfFile.Vrc6) != 0 && (a is >= 0x9000 and <= 0x9003 or >= 0xA000 and <= 0xA002 or >= 0xB000 and <= 0xB002))
            || ((x & NsfFile.Vrc7) != 0 && a is 0x9010 or 0x9030)
            || ((x & NsfFile.Fds) != 0 && a is >= 0x4040 and <= 0x408A)
            || ((x & NsfFile.Mmc5) != 0 && a is >= 0x5000 and <= 0x5015)
            || ((x & NsfFile.Namco163) != 0 && a is 0x4800 or 0xF800)
            || ((x & NsfFile.Sunsoft5B) != 0 && a is 0xC000 or 0xE000);
    }

    /// <summary>Calls a routine with a fake JSR and runs it until it returns or the cycle cap is reached.</summary>
    bool Call(int address, int cap)
    {
        cpu.S = 0xFD;
        cpu.Write(0x100 | cpu.S--, (byte)((Sentinel - 1) >> 8));
        cpu.Write(0x100 | cpu.S--, (byte)((Sentinel - 1) & 0xFF));
        cpu.PC = (ushort)address;
        callCycles = 0;
        while (cpu.PC != Sentinel)
        {
            if (callCycles >= cap) return false;
            callCycles += cpu.Step();
        }
        return true;
    }

    /// <summary>Resets the machine, runs INIT, then PLAY once per frame for the given duration. Returns the register writes in time order.</summary>
    public List<RegWrite> Run(double seconds)
    {
        log = [];
        Problem = null;
        Frames = 0;
        frameTime = -1;
        Array.Clear(ram);
        Array.Clear(exRam);
        mulA = mulB = 0;
        for (int p = 6; p < 16; p++) Array.Clear(pages[p]);

        // Program data: either the initial bank set or a straight copy to the load address.
        bool fds = (file.Expansion & NsfFile.Fds) != 0;
        if (file.Bankswitched)
        {
            for (int i = 0; i < 8; i++) Write(0x5FF8 + i, file.BankInit[i]);
            if (fds) { Write(0x5FF6, file.BankInit[6]); Write(0x5FF7, file.BankInit[7]); }
        }
        else
        {
            int first = file.LoadAddress >> 12;
            for (int p = first; p < 16; p++) MapBank(p, p - first);
        }

        // APU reset as the NSF spec asks.
        for (int a = 0x4000; a <= 0x4013; a++) Write(a, 0);
        Write(0x4015, 0x00);
        Write(0x4015, 0x0F);
        Write(0x4017, 0x40);

        cpu.A = (byte)song;
        cpu.X = (byte)(file.IsPal ? 1 : 0);
        cpu.Y = 0;
        cpu.P = 0x24;
        if (!Call(file.InitAddress, InitCycleCap))
            Problem = "The init routine did not return; playback may be incomplete.";

        int frames = (int)Math.Round(seconds * FrameRate);
        for (int f = 0; f < frames; f++)
        {
            frameTime = f;
            if (!Call(file.PlayAddress, PlayCycleCap))
                Problem ??= "The play routine did not return within a frame; playback may be incomplete.";
            Frames++;
        }
        return log;
    }
}
