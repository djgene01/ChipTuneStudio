using System.Diagnostics;
using System.Text.Json;

namespace ChipTuneStudio.Core;

/// <summary>Level of one channel's contribution to the mix (post fader / pan / EQ / ducking, before effects and master).</summary>
public sealed class ChannelLevel
{
    public int Index { get; set; }
    public string Name { get; set; } = "";
    public bool Muted { get; set; }
    public int Notes { get; set; }
    public double Peak { get; set; }
    public double Rms { get; set; }
    /// <summary>null when the channel is silent.</summary>
    public double? PeakDb { get; set; }
    public double? RmsDb { get; set; }
}

/// <summary>Energy of the master in one frequency band.</summary>
public sealed class SpectrumBand
{
    public string Name { get; set; } = "";
    public double LowHz { get; set; }
    public double HighHz { get; set; }
    /// <summary>Band level in dBFS (RMS of the band; -120 = empty).</summary>
    public double Db { get; set; }
    /// <summary>Share of the total energy in percent.</summary>
    public double Percent { get; set; }
}

/// <summary>Measurements of a render for mixing without ears. Serialise with ToJson().</summary>
public sealed class RenderAnalysis
{
    public int SampleRate { get; set; }
    public double DurationSeconds { get; set; }
    /// <summary>Largest absolute sample of the master (1.0 = full scale).</summary>
    public double Peak { get; set; }
    public double? PeakDb { get; set; }
    public double Rms { get; set; }
    public double? RmsDb { get; set; }
    /// <summary>Integrated loudness in LUFS (ITU-R BS.1770 K-weighting with gating); null for silence. Pop masters sit around -14..-9.</summary>
    public double? Lufs { get; set; }
    /// <summary>Peak-to-RMS ratio in dB (about 3 = square wave / crushed, 10..16 = dynamic mix).</summary>
    public double? CrestDb { get; set; }
    /// <summary>Samples at or above full scale (|x| &gt;= 0.9999) in the output.</summary>
    public int ClippedSamples { get; set; }
    /// <summary>"tanh" (classic soft clipper) or "lookahead" (song.fx.limiter).</summary>
    public string LimiterMode { get; set; } = "tanh";
    /// <summary>Peak level going INTO the limiter (1.0 = full scale).</summary>
    public double LimiterDrive { get; set; }
    /// <summary>True if the tanh soft clipper is audibly squashing the mix (drive above 1.2). Always false with the look-ahead limiter.</summary>
    public bool LimiterOverdriven { get; set; }
    /// <summary>Largest gain reduction of the look-ahead limiter in dB (0 with the tanh clipper).</summary>
    public double LimiterGainReductionDb { get; set; }
    /// <summary>Largest gain reduction of the master compressor in dB.</summary>
    public double CompressorGainReductionDb { get; set; }
    /// <summary>Mean of the master (should be about 0).</summary>
    public double DcOffset { get; set; }
    /// <summary>Side / mid energy ratio: 0 = mono, about 0.3..0.7 = wide mix, above 1 = more side than mid (phase problems in mono).</summary>
    public double StereoWidth { get; set; }
    public bool AllSamplesFinite { get; set; } = true;
    /// <summary>True if the song used the extended mix path (effects, sends, automation, synth features).</summary>
    public bool ExtendedMix { get; set; }
    public long RenderMs { get; set; }
    /// <summary>Eight bands from sub to air.</summary>
    public List<SpectrumBand> Spectrum { get; set; } = new();
    public List<ChannelLevel> Channels { get; set; } = new();
    /// <summary>Things the renderer ignored or clamped, and mix problems (overdriven limiter, clipping).</summary>
    public List<string> Warnings { get; set; } = new();

    public string ToJson(bool indented = true) =>
        JsonSerializer.Serialize(this, new JsonSerializerOptions(ProjectIO.Options) { WriteIndented = indented });
}

public static partial class Renderer
{
    static readonly (string Name, double Lo, double Hi)[] Bands =
    {
        ("sub", 20, 60), ("bass", 60, 150), ("lowMid", 150, 400), ("mid", 400, 1000),
        ("highMid", 1000, 2500), ("presence", 2500, 6000), ("brilliance", 6000, 12000), ("air", 12000, 20000),
    };

    /// <summary>Render the whole song (plus <paramref name="tailSeconds"/> of ring-out) and measure it.</summary>
    public static RenderAnalysis Analyze(Song song, ConsoleTemplate con, double tailSeconds = 0)
    {
        RenderAnalyzed(song, con, 0, -1, tailSeconds, out RenderAnalysis a);
        return a;
    }

    /// <summary>Render and measure in one go: master peak / RMS / LUFS / crest, limiter and compressor activity,
    /// an 8-band spectrum, and the level of every channel's contribution to the mix.</summary>
    public static float[] RenderAnalyzed(Song song, ConsoleTemplate con, int fromStep, int toStep, double tailSeconds, out RenderAnalysis analysis)
    {
        var stats = new RenderStats();
        var sw = Stopwatch.StartNew();
        var audio = RenderCore(song, con, fromStep, toStep, tailSeconds, stats, out double drive);
        sw.Stop();
        var a = AnalyzeAudio(audio);
        a.RenderMs = sw.ElapsedMilliseconds;
        a.LimiterDrive = Math.Round(drive, 4);
        a.LimiterMode = stats.LookaheadLimiter ? "lookahead" : "tanh";
        a.LimiterOverdriven = !stats.LookaheadLimiter && drive > LimiterOverdrive;
        a.LimiterGainReductionDb = Math.Round(stats.LimiterGainReductionDb, 2);
        a.CompressorGainReductionDb = Math.Round(stats.CompressorGainReductionDb, 2);
        a.ExtendedMix = stats.ExtendedMix;
        for (int c = 0; c < stats.ChannelPeak.Length; c++)
        {
            var ch = song.Channels[c];
            double rms = stats.Frames > 0 ? Math.Sqrt(stats.ChannelSumSq[c] / stats.Frames) : 0;
            a.Channels.Add(new ChannelLevel
            {
                Index = c, Name = ch.Name, Muted = ch.Muted, Notes = ch.Notes.Count,
                Peak = Math.Round(stats.ChannelPeak[c], 4), Rms = Math.Round(rms, 4),
                PeakDb = Db(stats.ChannelPeak[c]), RmsDb = Db(rms),
            });
        }
        a.Warnings.AddRange(SynthFeatures.FindWarnings(song, con));
        if (a.LimiterOverdriven)
            a.Warnings.Add($"the mix drives the output soft clipper (pre-limiter peak {drive:0.00}, full scale = 1.00): lower note / track volumes, or enable song.fx.limiter for a clean look-ahead limiter");
        if (a.ClippedSamples > 0) a.Warnings.Add($"{a.ClippedSamples} samples reach full scale");
        if (!a.AllSamplesFinite) a.Warnings.Add("the render contains non-finite samples");
        analysis = a;
        return audio;
    }

    static double? Db(double v) => v > 1e-9 ? Math.Round(20 * Math.Log10(v), 2) : null;

    /// <summary>Measure an interleaved stereo buffer (master metrics only; no channel levels or limiter information).</summary>
    public static RenderAnalysis AnalyzeAudio(float[] stereo, int sampleRate = SampleRate)
    {
        int n = stereo.Length / 2;
        var a = new RenderAnalysis { SampleRate = sampleRate, DurationSeconds = Math.Round(n / (double)sampleRate, 3) };
        double peak = 0, sum = 0, dc = 0, mid = 0, side = 0;
        int clipped = 0;
        bool finite = true;
        for (int i = 0; i < n; i++)
        {
            double l = stereo[2 * i], r = stereo[2 * i + 1];
            if (!double.IsFinite(l) || !double.IsFinite(r)) { finite = false; continue; }
            double al = Math.Abs(l), ar = Math.Abs(r);
            if (al > peak) peak = al;
            if (ar > peak) peak = ar;
            if (al >= 0.9999) clipped++;
            if (ar >= 0.9999) clipped++;
            sum += l * l + r * r;
            dc += l + r;
            double m = (l + r) * 0.5, s = (l - r) * 0.5;
            mid += m * m; side += s * s;
        }
        double rms = n == 0 ? 0 : Math.Sqrt(sum / (2.0 * n));
        a.Peak = Math.Round(peak, 4); a.Rms = Math.Round(rms, 4);
        a.PeakDb = Db(peak); a.RmsDb = Db(rms);
        a.CrestDb = rms > 1e-9 ? Math.Round(20 * Math.Log10(peak / rms), 2) : null;
        a.ClippedSamples = clipped;
        a.DcOffset = n == 0 ? 0 : Math.Round(dc / (2.0 * n), 5);
        a.StereoWidth = mid > 1e-12 ? Math.Round(Math.Sqrt(side / mid), 3) : 0;
        a.AllSamplesFinite = finite;
        if (finite)
        {
            a.Lufs = Lufs(stereo, sampleRate);
            a.Spectrum = Spectrum(stereo, sampleRate);
        }
        return a;
    }

    /// <summary>Integrated loudness (BS.1770-4: K-weighting, 400 ms blocks with 75 % overlap, -70 LUFS and -10 LU gates).</summary>
    static double? Lufs(float[] s, int sr)
    {
        int n = s.Length / 2, block = (int)(0.4 * sr), hop = block / 4;
        if (n < block) return null;
        // K-weighting: high shelf (+4 dB above ~1.7 kHz) then a 38 Hz high-pass
        double k = Math.Tan(Math.PI * 1681.974450955533 / sr), q = 0.7071752369554196, vh = Math.Pow(10, 3.999843853973347 / 20), vb = Math.Pow(vh, 0.4996667741545416);
        double a0 = 1 + k / q + k * k;
        double sb0 = (vh + vb * k / q + k * k) / a0, sb1 = 2 * (k * k - vh) / a0, sb2 = (vh - vb * k / q + k * k) / a0, sa1 = 2 * (k * k - 1) / a0, sa2 = (1 - k / q + k * k) / a0;
        k = Math.Tan(Math.PI * 38.13547087602444 / sr); q = 0.5003270373238773;
        a0 = 1 + k / q + k * k;
        double ha1 = 2 * (k * k - 1) / a0, ha2 = (1 - k / q + k * k) / a0;

        var sq = new double[n]; // K-weighted power, both channels summed
        for (int side = 0; side < 2; side++)
        {
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0, u1 = 0, u2 = 0, v1 = 0, v2 = 0;
            for (int i = 0; i < n; i++)
            {
                double x = s[2 * i + side];
                double y = sb0 * x + sb1 * x1 + sb2 * x2 - sa1 * y1 - sa2 * y2;
                x2 = x1; x1 = x; y2 = y1; y1 = y;
                double v = y - 2 * u1 + u2 - ha1 * v1 - ha2 * v2;
                u2 = u1; u1 = y; v2 = v1; v1 = v;
                sq[i] += v * v;
            }
        }
        var blocks = new List<double>();
        double acc = 0;
        for (int i = 0; i < block; i++) acc += sq[i];
        for (int start = 0; ; start += hop)
        {
            blocks.Add(acc / block);
            if (start + hop + block > n) break;
            for (int i = 0; i < hop; i++) acc += sq[start + block + i] - sq[start + i];
            if (acc < 0) acc = 0;
        }
        static double L(double ms) => -0.691 + 10 * Math.Log10(ms);
        var gated = blocks.Where(b => b > 0 && L(b) > -70).ToList();
        if (gated.Count == 0) return null;
        double rel = L(gated.Average()) - 10;
        var final = gated.Where(b => L(b) > rel).ToList();
        if (final.Count == 0) return null;
        return Math.Round(L(final.Average()), 2);
    }

    static List<SpectrumBand> Spectrum(float[] s, int sr)
    {
        const int N = 4096;
        int n = s.Length / 2;
        var power = new double[Bands.Length];
        var win = new double[N];
        double wsum = 0;
        for (int i = 0; i < N; i++) { win[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N); wsum += win[i] * win[i]; }
        var re = new double[N]; var im = new double[N];
        int count = 0;
        for (int start = 0; start + N <= n || (count == 0 && start == 0); start += N / 2)
        {
            for (int i = 0; i < N; i++)
            {
                int j = start + i;
                re[i] = j < n ? (s[2 * j] + s[2 * j + 1]) * 0.5 * win[i] : 0;
                im[i] = 0;
            }
            Fft(re, im);
            for (int b = 0; b < Bands.Length; b++)
            {
                int k0 = Math.Max(1, (int)Math.Ceiling(Bands[b].Lo * N / sr)), k1 = Math.Min(N / 2, (int)Math.Ceiling(Bands[b].Hi * N / sr));
                double p = 0;
                for (int kk = k0; kk < k1; kk++) p += re[kk] * re[kk] + im[kk] * im[kk];
                power[b] += 2 * p / (N * wsum);
            }
            count++;
            if (n < N) break;
        }
        double total = 0;
        for (int b = 0; b < power.Length; b++) { power[b] /= Math.Max(1, count); total += power[b]; }
        var res = new List<SpectrumBand>();
        for (int b = 0; b < Bands.Length; b++)
            res.Add(new SpectrumBand
            {
                Name = Bands[b].Name, LowHz = Bands[b].Lo, HighHz = Bands[b].Hi,
                Db = power[b] > 1e-12 ? Math.Round(10 * Math.Log10(power[b]), 2) : -120,
                Percent = total > 0 ? Math.Round(100 * power[b] / total, 2) : 0,
            });
        return res;
    }

    /// <summary>In-place radix-2 FFT (length must be a power of two).</summary>
    static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr; im[b] = im[a] - ti;
                    re[a] += tr; im[a] += ti;
                    double nr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr; cr = nr;
                }
            }
        }
    }
}
