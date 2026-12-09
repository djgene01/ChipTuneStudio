namespace ChipTuneStudio.Core;

/// <summary>
/// Factories for the individual sound-chip channels. Each one quantises pitch to the chip's real period
/// register and volume to its real DAC steps, so limits and detuning match the hardware.
/// </summary>
public static class Chips
{
    const double NesCpu = 1789773;   // 2A03 (NTSC)
    const double SnClock = 3579545;  // SN76489 in SMS / Genesis
    const double AyClock = 1773400;  // AY-3-8912 in the ZX Spectrum 128
    const double PceClock = 3579545; // HuC6280
    const double TiaClock = 31440;   // TIA audio clock (NTSC)

    static float[] Bits(string s) => s.Select(c => c == '1' ? 1f : 0f).ToArray();

    static readonly float[][] NesDuty = { Bits("01000000"), Bits("01100000"), Bits("01111000"), Bits("10011111") };
    static readonly float[][] GbDuty = { Bits("00000001"), Bits("10000001"), Bits("10000111"), Bits("01111110") };
    static readonly float[] Square2 = Bits("10");
    static readonly float[] NesTri = Enumerable.Range(0, 32).Select(i => (i < 16 ? 15 - i : i - 16) / 15f).ToArray();
    static readonly float[][] Vrc6Duty = Enumerable.Range(0, 8).Select(d => Bits(new string('1', d + 1) + new string('0', 15 - d))).ToArray();
    static readonly float[] Vrc6SawTable = Enumerable.Range(0, 14).Select(i => (i / 2) / 6f).ToArray();
    static readonly float[] TiaDiv6 = Bits("111000");
    static readonly float[] TiaDiv31 = Bits(new string('1', 18) + new string('0', 13));
    static readonly float[] TiaPoly4 = Bits("111100010011010");

    static readonly double[] NesNoiseRates =
        new double[] { 4, 8, 16, 32, 64, 96, 128, 160, 202, 254, 380, 508, 762, 1016, 2034, 4068 }.Select(p => NesCpu / p).ToArray();
    static readonly double[] GbNoiseRates =
        (from s in Enumerable.Range(0, 14) from r in Enumerable.Range(0, 8) select 524288.0 / (r == 0 ? 0.5 : r) / Math.Pow(2, s + 1)).Distinct().ToArray();
    static readonly double[] SnNoiseRates = { SnClock / 16 / 16, SnClock / 16 / 32, SnClock / 16 / 64 };
    static readonly double[] AyNoiseRates = Enumerable.Range(1, 31).Select(n => AyClock / (16.0 * n)).ToArray();
    static readonly double[] PceNoiseRates = Enumerable.Range(1, 31).Select(n => PceClock / (64.0 * n)).ToArray();
    static readonly double[] TiaNoiseRates = Enumerable.Range(1, 32).Select(n => TiaClock / n).ToArray();

    static double Vol4(double v) => Math.Round(Math.Clamp(v, 0, 1) * 15) / 15;

    /// <summary>SN76489: 16 levels in 2 dB attenuation steps.</summary>
    static double SnVol(double v)
    {
        if (v <= 0.02) return 0;
        int att = (int)Math.Round(-20 * Math.Log10(v) / 2);
        return att >= 15 ? 0 : Math.Pow(10, -2.0 * att / 20);
    }

    /// <summary>AY-3-8910: 16 logarithmic levels (~3 dB per step).</summary>
    static double AyVol(double v)
    {
        if (v <= 0.01) return 0;
        int lvl = 15 + (int)Math.Round(2 * Math.Log2(Math.Min(v, 1))); // nearest level by amplitude
        return lvl <= 0 ? 0 : Math.Pow(2, (lvl - 15) / 2.0);
    }

    /// <summary>HuC6280: 32 levels in 1.5 dB steps.</summary>
    static double PceVol(double v)
    {
        if (v <= 0.01) return 0;
        int lvl = 31 + (int)Math.Round(20 * Math.Log10(Math.Min(v, 1)) / 1.5); // nearest level by amplitude
        return lvl <= 0 ? 0 : Math.Pow(10, -1.5 * (31 - lvl) / 20);
    }

    static double NearestLog(double[] rates, double want)
    {
        double best = rates[0], bestD = double.MaxValue;
        foreach (var r in rates)
        {
            double d = Math.Abs(Math.Log(r / want));
            if (d < bestD) { bestD = d; best = r; }
        }
        return best;
    }

    /// <summary>Maps a note to a noise shift rate: higher notes = brighter noise.</summary>
    static double NoiseRate(double semis) => Music.Freq(semis) * 32;

    static StepVoice Noise(double sr, double[] rates, Lfsr lng, Lfsr sht, Func<double, double> vol) =>
        new(sr, (v, inst, p) =>
        {
            v.SetNoise(inst.NoiseShort ? sht : lng);
            v.StepRate = NearestLog(rates, NoiseRate(p.Semis));
            v.Gain = vol(p.Volume) * 0.8;
        });

    sealed class WaveSource
    {
        int[]? _data; string? _name; float[]? _table;
        public float[] Get(Instrument inst, int len, int levels)
        {
            if (inst.WaveData is { Length: > 0 } d)
            {
                if (!ReferenceEquals(d, _data) || _table == null) { _data = d; _name = null; _table = Waves.FromData(d, len, levels); }
                return _table;
            }
            string name = inst.Wave ?? "triangle";
            if (name != _name || _table == null) { _name = name; _data = null; _table = Waves.Named(name, len, levels); }
            return _table;
        }
    }

    // ---------- NES / Famicom (Ricoh 2A03) ----------
    public static IVoice NesPulse(double sr) => new StepVoice(sr, (v, inst, p) =>
    {
        v.SetTable(NesDuty[Math.Clamp(p.Duty, 0, 3)]);
        double t = Math.Clamp(Math.Round(NesCpu / (16 * p.Freq) - 1), 8, 2047);
        v.StepRate = NesCpu / (16 * (t + 1)) * 8;
        v.Gain = Vol4(p.Volume);
    });

    public static IVoice NesTriangle(double sr) => new StepVoice(sr, (v, inst, p) =>
    {
        v.SetTable(NesTri);
        double t = Math.Clamp(Math.Round(NesCpu / (32 * p.Freq) - 1), 2, 2047);
        v.StepRate = NesCpu / (t + 1);
        v.Gain = p.Volume > 0.01 ? 1 : 0; // the triangle has no volume control
    });

    public static IVoice NesNoise(double sr) => Noise(sr, NesNoiseRates, new Lfsr(15, 0, 1), new Lfsr(15, 0, 6), Vol4);
    public static IVoice NesDpcm(double sr) => new SampleVoice(sr, SampleVoice.Mode.Dpcm);

    // ---------- Konami VRC6 expansion ----------
    public static IVoice Vrc6Pulse(double sr) => new StepVoice(sr, (v, inst, p) =>
    {
        v.SetTable(Vrc6Duty[Math.Clamp(p.Duty, 0, 7)]);
        double t = Math.Clamp(Math.Round(NesCpu / (16 * p.Freq) - 1), 1, 4095);
        v.StepRate = NesCpu / (t + 1);
        v.Gain = Vol4(p.Volume);
    });

    public static IVoice Vrc6Saw(double sr) => new StepVoice(sr, (v, inst, p) =>
    {
        v.SetTable(Vrc6SawTable);
        double t = Math.Clamp(Math.Round(NesCpu / (14 * p.Freq) - 1), 1, 4095);
        v.StepRate = NesCpu / (t + 1);
        v.Gain = Math.Round(Math.Clamp(p.Volume, 0, 1) * 42) / 42;
    });

    // ---------- Game Boy (DMG) ----------
    public static IVoice GbPulse(double sr) => new StepVoice(sr, (v, inst, p) =>
    {
        v.SetTable(GbDuty[Math.Clamp(p.Duty, 0, 3)]);
        double x = Math.Clamp(Math.Round(2048 - 131072 / p.Freq), 0, 2047);
        v.StepRate = 131072 / (2048 - x) * 8;
        v.Gain = Vol4(p.Volume);
    });

    public static IVoice GbWave(double sr)
    {
        var src = new WaveSource();
        return new StepVoice(sr, (v, inst, p) =>
        {
            v.SetTable(src.Get(inst, 32, 15));
            double x = Math.Clamp(Math.Round(2048 - 65536 / p.Freq), 0, 2047);
            v.StepRate = 65536 / (2048 - x) * 32;
            v.Gain = p.Volume >= 0.75 ? 1 : p.Volume >= 0.375 ? 0.5 : p.Volume >= 0.125 ? 0.25 : 0; // only 4 volume shifts
        });
    }

    public static IVoice GbNoise(double sr) => Noise(sr, GbNoiseRates, new Lfsr(15, 0, 1), new Lfsr(15, 0, 1, 6), Vol4);

    // ---------- SN76489 (Master System / Game Gear / Genesis PSG) ----------
    public static IVoice SnSquare(double sr) => new StepVoice(sr, (v, inst, p) =>
    {
        v.SetTable(Square2);
        double n = Math.Clamp(Math.Round(SnClock / (32 * p.Freq)), 1, 1023);
        v.StepRate = SnClock / (32 * n) * 2;
        v.Gain = SnVol(p.Volume);
    });

    public static IVoice SnNoise(double sr) => Noise(sr, SnNoiseRates, new Lfsr(16, 0, 3, -1, 0x8000), new Lfsr(16, 0, -1, -1, 0x8000), SnVol);

    // ---------- AY-3-8910 / YM2149 ----------
    public static IVoice Ay(double sr)
    {
        var tone = new StepVoice(sr, (v, inst, p) =>
        {
            v.SetTable(Square2);
            double n = Math.Clamp(Math.Round(AyClock / (16 * p.Freq)), 1, 4095);
            v.StepRate = AyClock / (16 * n) * 2;
            v.Gain = AyVol(p.Volume);
        });
        var lfsr = new Lfsr(17, 0, 3);
        var noise = new StepVoice(sr, (v, inst, p) =>
        {
            v.SetNoise(lfsr);
            v.StepRate = inst.NoisePeriod > 0
                ? AyClock / (16.0 * Math.Clamp(inst.NoisePeriod, 1, 31))
                : NearestLog(AyNoiseRates, NoiseRate(p.Semis));
            v.Gain = AyVol(p.Volume) * 0.8;
        });
        return new AyVoice(tone, noise);
    }

    // ---------- Atari 2600 TIA ----------
    public static IVoice Tia(double sr)
    {
        var lfsr = new Lfsr(9, 0, 4);
        return new StepVoice(sr, (v, inst, p) =>
        {
            v.Gain = Vol4(p.Volume);
            if (inst.Wave == "noise")
            {
                v.SetNoise(lfsr);
                v.StepRate = NearestLog(TiaNoiseRates, NoiseRate(p.Semis));
                return;
            }
            var table = inst.Wave switch { "lead" => TiaDiv6, "bass" => TiaDiv31, "buzz" => TiaPoly4, _ => Square2 };
            v.SetTable(table);
            double n = Math.Clamp(Math.Round(TiaClock / (table.Length * p.Freq) - 1), 0, 31); // only 32 pitches!
            v.StepRate = TiaClock / (n + 1);
        });
    }

    // ---------- PC Engine / TurboGrafx-16 (HuC6280) ----------
    public static IVoice Pce(double sr, bool noiseCapable)
    {
        var src = new WaveSource();
        var lfsr = new Lfsr(15, 0, 1);
        return new StepVoice(sr, (v, inst, p) =>
        {
            v.Gain = PceVol(p.Volume);
            if (noiseCapable && inst.Wave == "noise")
            {
                v.SetNoise(lfsr);
                v.StepRate = NearestLog(PceNoiseRates, NoiseRate(p.Semis));
                v.Gain *= 0.8;
                return;
            }
            v.SetTable(src.Get(inst, 32, 31));
            double n = Math.Clamp(Math.Round(PceClock / (32 * p.Freq)), 1, 4095);
            v.StepRate = PceClock / n;
        });
    }

    public static IVoice Sid(double sr) => new SidVoice(sr);
    public static IVoice Fm(double sr) => new FmVoice(sr);
    /// <summary>YM2151 (OPM) channel: the YM2612-style 4-operator voice; channel 8 can turn operator 4 into noise.</summary>
    public static IVoice Opm(double sr, bool noiseCapable) => new FmVoice(sr, noiseCapable);
    /// <summary>YM2413 (OPLL) channel: 2 operators, waveforms 0..1 (sine and half-sine) - Sega Master System FM Sound Unit.</summary>
    public static IVoice Opll(double sr) => new OplVoice(sr, false, 1);
    /// <summary>YM3812 (OPL2) channel: 2 operators, waveforms 0..3.</summary>
    public static IVoice Opl2(double sr) => new OplVoice(sr, false, 3);
    /// <summary>YMF262 (OPL3) channel: waveforms 0..7; fourOp = one of the six channels that can play 4-operator patches.</summary>
    public static IVoice Opl3(double sr, bool fourOp) => new OplVoice(sr, fourOp, 7);
    /// <summary>MSM6258-style ADPCM drum channel (Sharp X68000).</summary>
    public static IVoice Adpcm(double sr) => new SampleVoice(sr, SampleVoice.Mode.Adpcm);
    public static IVoice Snes(double sr) => new SampleVoice(sr, SampleVoice.Mode.Snes);
    public static IVoice Amiga(double sr) => new SampleVoice(sr, SampleVoice.Mode.Amiga);
}
