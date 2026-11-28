using System.Collections.Concurrent;

namespace ChipTuneStudio.Core;

public sealed class Sample
{
    public float[] Data = Array.Empty<float>();
    /// <summary>-1 = one-shot.</summary>
    public int LoopStart = -1;
    /// <summary>Sample rate at which the data plays BaseFreq.</summary>
    public double Rate;
    public double BaseFreq;
}

/// <summary>Procedurally generated sample set used by the sample-based consoles (SNES, Amiga, NES DPCM).</summary>
public static class SampleBank
{
    const double C4 = 261.6256;
    const int Cycle = 64;
    const double R = C4 * Cycle; // ~16.7 kHz: 64 samples per cycle at C4

    static readonly ConcurrentDictionary<string, Sample> Cache = new();
    static readonly ConcurrentDictionary<string, Sample> DpcmCache = new();

    public static readonly string[] Names =
    {
        "square", "pulse25", "saw", "triangle", "sine", "strings", "piano", "flute", "brass", "organ",
        "choir", "bell", "bass", "kick", "snare", "hihat", "openhat", "tom", "crash", "clap", "rim"
    };

    public static Sample Get(string name) => Cache.GetOrAdd(name.ToLowerInvariant(), Build);

    public static Sample GetDpcm(string name) => DpcmCache.GetOrAdd(name.ToLowerInvariant(), n => ToDpcm(Get(n)));

    /// <summary>Resample to 33.1 kHz and run through the 2A03's 1-bit delta modulator (7-bit counter, +/-2 steps).</summary>
    public static Sample ToDpcm(Sample src)
    {
        const double rate = 33144;
        int len = (int)Math.Min(src.Data.Length * rate / src.Rate, rate * 0.5);
        var data = new float[len];
        int counter = 64;
        for (int i = 0; i < len; i++)
        {
            double sp = i * src.Rate / rate;
            int si = (int)sp;
            double v = si + 1 < src.Data.Length ? src.Data[si] + (src.Data[si + 1] - src.Data[si]) * (sp - si) : 0;
            double target = 64 + v * 60;
            counter = Math.Clamp(counter + (target > counter ? 2 : -2), 0, 127);
            data[i] = (counter - 64) / 64f;
        }
        return new Sample { Data = data, LoopStart = -1, Rate = rate, BaseFreq = C4 };
    }

    static Sample Looped(float[] d) => new() { Data = Normalize(d), LoopStart = 0, Rate = R, BaseFreq = C4 };
    static Sample OneShot(float[] d) => new() { Data = Normalize(d), LoopStart = -1, Rate = R, BaseFreq = C4 };

    static float[] Normalize(float[] d)
    {
        float peak = 0;
        foreach (var x in d) peak = Math.Max(peak, Math.Abs(x));
        if (peak > 0) for (int i = 0; i < d.Length; i++) d[i] *= 0.9f / peak;
        return d;
    }

    static float[] Harmonics(int maxH, Func<int, double> amp)
    {
        var d = new float[Cycle];
        for (int h = 1; h <= maxH; h++)
        {
            double a = amp(h);
            if (a == 0) continue;
            for (int i = 0; i < Cycle; i++) d[i] += (float)(a * Math.Sin(2 * Math.PI * h * i / Cycle));
        }
        return d;
    }

    static double Gauss(double x, double w) => Math.Exp(-x * x / (2 * w * w));

    static Sample Build(string name)
    {
        var rng = new Random(1234);
        switch (name)
        {
            case "square": return Looped(Harmonics(23, h => h % 2 == 1 ? 1.0 / h : 0));
            case "pulse25": return Looped(Harmonics(24, h => Math.Sin(Math.PI * h * 0.25) / h));
            case "saw": return Looped(Harmonics(24, h => 1.0 / h));
            case "triangle": return Looped(Harmonics(15, h => h % 2 == 1 ? (h % 4 == 1 ? 1.0 : -1.0) / (h * h) : 0));
            case "sine": return Looped(Harmonics(1, _ => 1));
            case "flute": return Looped(Harmonics(4, h => h switch { 1 => 1, 2 => 0.25, 3 => 0.1, _ => 0.04 }));
            case "brass": return Looped(Harmonics(20, h => 1.0 / Math.Pow(h, 1.3)));
            case "organ": return Looped(Harmonics(8, h => h switch { 1 => 1, 2 => 0.8, 3 => 0.5, 4 => 0.6, 6 => 0.3, 8 => 0.4, _ => 0 }));
            case "bass": return Looped(Harmonics(6, h => h switch { 1 => 1, 2 => 0.6, 3 => 0.35, 4 => 0.2, 5 => 0.1, _ => 0.05 }));
            case "choir":
                return Looped(Harmonics(20, h => (1.0 / h) * (Gauss(h * C4 - 650, 150) + 0.7 * Gauss(h * C4 - 1100, 200) + 0.15)));
            case "strings":
            {
                // three detuned saws; cycle counts 127/128/129 make the 8192-sample loop seamless
                const int len = Cycle * 128;
                var d = new float[len];
                foreach (int cycles in new[] { 127, 128, 129 })
                    for (int h = 1; h <= 16; h++)
                    {
                        double a = 1.0 / Math.Pow(h, 1.2), ph = rng.NextDouble() * 6.28;
                        for (int i = 0; i < len; i++) d[i] += (float)(a * Math.Sin(2 * Math.PI * h * cycles * i / len + ph));
                    }
                return Looped(d);
            }
            case "piano":
            {
                const int len = Cycle * 96;
                var d = new float[len];
                for (int h = 1; h <= 14; h++)
                    for (int i = 0; i < len; i++)
                    {
                        double t = Math.Min(i, len - Cycle) / R; // freeze the spectrum over the final (looped) cycle
                        d[i] += (float)(Math.Exp(-t * h * 3.0) / h * Math.Sin(2 * Math.PI * h * i / Cycle));
                    }
                return new Sample { Data = Normalize(d), LoopStart = len - Cycle, Rate = R, BaseFreq = C4 };
            }
            case "bell":
            {
                int len = (int)R;
                var d = new float[len];
                double[] ratio = { 1, 2.76, 5.4, 8.93 }, amp = { 1, 0.6, 0.4, 0.25 };
                for (int k = 0; k < 4; k++)
                    for (int i = 0; i < len; i++)
                    {
                        double t = i / R;
                        d[i] += (float)(amp[k] * Math.Exp(-t * (3 + ratio[k])) * Math.Sin(2 * Math.PI * C4 * ratio[k] * t));
                    }
                return OneShot(d);
            }
            case "kick": return OneShot(Sweep(0.3, t => 45 + 140 * Math.Exp(-t * 30), t => Math.Exp(-t * 9)));
            case "tom": return OneShot(Sweep(0.35, t => 90 + 120 * Math.Exp(-t * 18), t => Math.Exp(-t * 8)));
            case "snare":
            {
                int len = (int)(R * 0.25);
                var d = new float[len];
                for (int i = 0; i < len; i++)
                {
                    double t = i / R;
                    d[i] = (float)((rng.NextDouble() * 2 - 1) * Math.Exp(-t * 18) * 0.8
                                   + Math.Sin(2 * Math.PI * 190 * t) * Math.Exp(-t * 25) * 0.6);
                }
                return OneShot(d);
            }
            case "hihat": return OneShot(HpNoise(rng, 0.06, 70, 0));
            case "openhat": return OneShot(HpNoise(rng, 0.35, 10, 0));
            case "crash": return OneShot(HpNoise(rng, 1.0, 4, 0.3));
            case "clap":
            {
                // three quick noise bursts followed by a short tail
                int len = (int)(R * 0.28);
                var d = new float[len];
                double prev = 0;
                for (int i = 0; i < len; i++)
                {
                    double t = i / R, n = rng.NextDouble() * 2 - 1;
                    double env = t < 0.03 ? Math.Exp(-(t % 0.01) * 280) : Math.Exp(-(t - 0.03) * 22);
                    d[i] = (float)(((n - prev) * 0.5 + n * 0.45) * env);
                    prev = n;
                }
                return OneShot(d);
            }
            case "rim":
            {
                int len = (int)(R * 0.09);
                var d = new float[len];
                for (int i = 0; i < len; i++)
                {
                    double t = i / R;
                    d[i] = (float)(Math.Sin(2 * Math.PI * 1720 * t) * Math.Exp(-t * 90)
                                   + Math.Sin(2 * Math.PI * 470 * t) * Math.Exp(-t * 60) * 0.6
                                   + (rng.NextDouble() * 2 - 1) * Math.Exp(-t * 220) * 0.35);
                }
                return OneShot(d);
            }
            default: return Get("square");
        }
    }

    static float[] Sweep(double seconds, Func<double, double> freq, Func<double, double> amp)
    {
        int len = (int)(R * seconds);
        var d = new float[len];
        double ph = 0;
        for (int i = 0; i < len; i++)
        {
            double t = i / R;
            ph += freq(t) / R;
            d[i] = (float)(Math.Sin(2 * Math.PI * ph) * amp(t));
        }
        return d;
    }

    static float[] HpNoise(Random rng, double seconds, double decay, double lowMix)
    {
        int len = (int)(R * seconds);
        var d = new float[len];
        double prev = 0;
        for (int i = 0; i < len; i++)
        {
            double n = rng.NextDouble() * 2 - 1;
            d[i] = (float)(((n - prev) * 0.5 + n * lowMix) * Math.Exp(-(i / R) * decay));
            prev = n;
        }
        return d;
    }
}

/// <summary>Named single-cycle wavetables for the wavetable chips (Game Boy, PC Engine).</summary>
public static class Waves
{
    public static readonly string[] Names = { "sine", "triangle", "saw", "square", "pulse25", "pulse12", "organ", "bass", "bell" };

    public static float[] Named(string name, int len, int levels)
    {
        var t = new float[len];
        for (int i = 0; i < len; i++)
        {
            double p = (i + 0.5) / len, a = 2 * Math.PI * p;
            double v = name switch
            {
                "sine" => Math.Sin(a),
                "saw" => 2 * p - 1,
                "square" => p < 0.5 ? 1 : -1,
                "pulse25" => p < 0.25 ? 1 : -1,
                "pulse12" => p < 0.125 ? 1 : -1,
                "organ" => (Math.Sin(a) + 0.6 * Math.Sin(2 * a) + 0.4 * Math.Sin(4 * a)) / 1.7,
                "bass" => (Math.Sin(a) + 0.5 * Math.Sin(2 * a) + 0.25 * Math.Sin(3 * a)) / 1.5,
                "bell" => (Math.Sin(a) + 0.5 * Math.Sin(5 * a)) / 1.4,
                _ => 1 - 4 * Math.Abs(p - 0.5), // triangle
            };
            t[i] = (float)(Math.Round((v * 0.5 + 0.5) * levels) / levels);
        }
        return t;
    }

    public static float[] FromData(int[] data, int len, int levels)
    {
        var t = new float[len];
        for (int i = 0; i < len; i++)
            t[i] = Math.Clamp(data[i * data.Length / len], 0, levels) / (float)levels;
        return t;
    }
}
