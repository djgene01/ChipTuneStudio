namespace ChipTuneStudio.Core.GameMusic;

/// <summary>
/// Turns the S-DSP register writes of an SPC (SNES) into notes. SNES music plays recorded samples at a pitch ratio, so
/// the note of a voice depends on the sample: every sample the music uses is decoded and its own pitch measured
/// (autocorrelation of its loop); samples without a clear pitch are drums (kick / snare / hat / cymbal by brightness).
/// </summary>
public static class SpcDecoder
{
    public sealed class SampleInfo
    {
        public int Source { get; set; }
        /// <summary>Length of one cycle in samples at pitch $1000 (32 kHz); NaN = no clear pitch.</summary>
        public double Period { get; set; } = double.NaN;
        public double Confidence { get; set; }
        public bool Loops { get; set; }
        public int Length { get; set; }
        public bool Drum { get; set; }
        public int DrumKey { get; set; }
        public float[] Pcm { get; set; } = Array.Empty<float>();
        public int LoopStart { get; set; } = -1;
        /// <summary>MIDI note the sample plays at pitch $1000 (NaN for drums).</summary>
        public double RootNote => double.IsFinite(Period) && Period > 0 ? NoteTracker.MidiOf(32000 / Period) : double.NaN;
    }

    public sealed class Result
    {
        public NoteTracker Tracker { get; } = new();
        public Dictionary<int, SampleInfo> Samples { get; } = new();
        public List<string> Warnings { get; } = new();
    }

    public static Result Decode(IReadOnlyList<RegWrite> writes, byte[] initialDsp, byte[] ram, double seconds)
    {
        var res = new Result();
        var tr = res.Tracker;
        var dsp = (byte[])initialDsp.Clone();
        var part = new int[8];
        for (int v = 0; v < 8; v++) part[v] = tr.AddPart($"Channel {v + 1}", 0);
        int drums = tr.AddPart("Drums", 0, drums: true);

        var on = new bool[8]; var trigger = new bool[8]; var src = new int[8]; var endAt = new double[8];
        SampleInfo Info(int srcn)
        {
            if (res.Samples.TryGetValue(srcn, out var si)) return si;
            si = Analyse(ram, dsp[0x5D], srcn);
            res.Samples[srcn] = si;
            return si;
        }
        int Pitch(int v) => (dsp[v * 16 + 2] | (dsp[v * 16 + 3] << 8)) & 0x3FFF;
        int Vel(int v)
        {
            int l = Math.Abs((sbyte)dsp[v * 16]), r = Math.Abs((sbyte)dsp[v * 16 + 1]);
            return Math.Clamp(Math.Max(l, r), 0, 127);
        }

        void Sample(double time)
        {
            for (int v = 0; v < 8; v++)
            {
                if (on[v] && time >= endAt[v]) on[v] = false;
                if (!on[v]) { tr.Update(part[v], time, double.NaN, 0, false); trigger[v] = false; continue; }
                var si = Info(src[v]);
                if (si.Drum) { tr.Update(part[v], time, double.NaN, 0, false); trigger[v] = false; continue; }
                double ratio = Pitch(v) / 4096.0;
                double midi = ratio > 0 ? si.RootNote + 12 * Math.Log2(ratio) : double.NaN;
                tr.Update(part[v], time, midi, on[v] ? Math.Max(1, Vel(v)) : 0, trigger[v], src[v]);
                trigger[v] = false;
            }
        }

        double last = 0;
        bool noiseUsed = false;
        foreach (var w in writes)
        {
            if (w.Time > seconds) break;
            if (w.Time - last > 0.001) { Sample(last); last = w.Time; }
            int a = w.Address & 0x7F, val = w.Value & 0xFF;
            dsp[a] = (byte)val;
            if (a == 0x4C)
            {
                for (int v = 0; v < 8; v++)
                {
                    if ((val >> v & 1) == 0) continue;
                    src[v] = dsp[v * 16 + 4];
                    var si = Info(src[v]);
                    bool noise = (dsp[0x3D] >> v & 1) != 0;
                    double rate = 32000 * Math.Max(1, Pitch(v)) / 4096.0;
                    if (si.Drum || noise)
                    {
                        noiseUsed |= noise;
                        int key = noise ? 42 : si.DrumKey;
                        tr.Hit(drums, w.Time, key, Math.Max(1, Vel(v)), Math.Min(0.5, si.Length / rate));
                        on[v] = false;
                        continue;
                    }
                    on[v] = true; trigger[v] = true;
                    endAt[v] = si.Loops ? double.MaxValue : w.Time + si.Length / rate;
                }
            }
            else if (a == 0x5C)
            {
                for (int v = 0; v < 8; v++) if ((val >> v & 1) != 0) on[v] = false;
            }
        }
        Sample(last);
        tr.Finish(Math.Min(seconds, Math.Max(last, 0) + 0.05));
        if (noiseUsed) res.Warnings.Add("voices using the DSP noise generator became hi-hat hits");
        int drumKinds = res.Samples.Values.Count(s => s.Drum);
        if (drumKinds > 0) res.Warnings.Add($"{drumKinds} samples without a clear pitch became drum keys (kick / snare / hat / cymbal guessed from how bright they sound)");
        return res;
    }

    /// <summary>Decode a sample and measure its pitch.</summary>
    public static SampleInfo Analyse(byte[] ram, byte dir, int srcn)
    {
        var si = new SampleInfo { Source = srcn };
        float[] pcm;
        int loopStart; bool loops;
        try { pcm = Brr.DecodeSource(ram, dir, srcn, out loopStart, out loops); }
        catch (Exception) { pcm = Array.Empty<float>(); loopStart = -1; loops = false; }
        si.Pcm = pcm; si.Loops = loops; si.LoopStart = loopStart; si.Length = pcm.Length;
        if (pcm.Length < 32) { si.Drum = true; si.DrumKey = 38; return si; }

        // the analysis buffer: the loop repeated (that is what the voice plays while a note holds) or the body of a one-shot
        const int N = 4096;
        var x = new float[N];
        int loopLen = loops && loopStart >= 0 ? pcm.Length - loopStart : 0;
        if (loopLen >= 8)
            for (int i = 0; i < N; i++) x[i] = pcm[loopStart + i % loopLen];
        else
        {
            int from = Math.Min(pcm.Length / 8, Math.Max(0, pcm.Length - N));
            int n = Math.Min(N, pcm.Length - from);
            Array.Copy(pcm, from, x, 0, n);
            if (n < N) Array.Resize(ref x, n);
        }
        (si.Period, si.Confidence) = DetectPeriod(x);
        bool pitched = double.IsFinite(si.Period) && (loopLen >= 8 ? si.Confidence >= 0.6 : si.Confidence >= 0.8);
        if (pitched) return si;

        si.Drum = true; si.Period = double.NaN;
        // brightness (zero crossings) and length pick the drum
        int zc = 0, m = Math.Min(pcm.Length, 4096);
        for (int i = 1; i < m; i++) if ((pcm[i] >= 0) != (pcm[i - 1] >= 0)) zc++;
        double zcr = (double)zc / m;
        double secs = pcm.Length / 32000.0;
        si.DrumKey = zcr < 0.06 ? 36 : zcr < 0.22 ? 38 : secs > 0.45 ? 49 : secs > 0.2 ? 46 : 42;
        return si;
    }

    /// <summary>Period in samples of a (nearly) periodic signal by normalised autocorrelation, and how periodic it is (0..1).</summary>
    public static (double Period, double Confidence) DetectPeriod(float[] x)
    {
        int n = x.Length;
        int maxLag = Math.Min(2000, n / 2);
        if (maxLag < 8) return (double.NaN, 0);
        var r = new double[maxLag + 1];
        for (int lag = 1; lag <= maxLag; lag++)
        {
            double s = 0, e1 = 0, e2 = 0;
            for (int i = 0; i + lag < n; i++) { s += x[i] * x[i + lag]; e1 += x[i] * x[i]; e2 += x[i + lag] * (double)x[i + lag]; }
            r[lag] = e1 > 0 && e2 > 0 ? s / Math.Sqrt(e1 * e2) : 0;
        }
        int start = 1;
        while (start < maxLag && r[start] > 0) start++;  // past the lobe around lag 0
        double best = 0;
        for (int lag = start; lag < maxLag; lag++) best = Math.Max(best, r[lag]);
        if (best <= 0.2) return (double.NaN, best);
        for (int lag = Math.Max(start, 2); lag < maxLag; lag++)
        {
            if (r[lag] >= 0.9 * best && r[lag] >= r[lag - 1] && r[lag] >= r[lag + 1])
            {
                double a = r[lag - 1], b = r[lag], c = r[lag + 1], den = a - 2 * b + c;
                double shift = Math.Abs(den) > 1e-12 ? 0.5 * (a - c) / den : 0;
                return (lag + Math.Clamp(shift, -0.5, 0.5), b);
            }
        }
        return (double.NaN, best);
    }
}
