using static ChipTuneStudio.Core.SynthFeatures;

namespace ChipTuneStudio.Core;

/// <summary>RBJ biquad (transposed direct form II), one channel.</summary>
struct Biquad
{
    double _b0, _b1, _b2, _a1, _a2, _z1, _z2;

    public double Process(double x)
    {
        double y = _b0 * x + _z1;
        _z1 = _b1 * x - _a1 * y + _z2;
        _z2 = _b2 * x - _a2 * y;
        return y;
    }

    void Set(double b0, double b1, double b2, double a0, double a1, double a2)
    {
        _b0 = b0 / a0; _b1 = b1 / a0; _b2 = b2 / a0; _a1 = a1 / a0; _a2 = a2 / a0;
    }

    static double W(double hz, int sr) => 2 * Math.PI * Math.Clamp(hz, 10, sr * 0.45) / sr;

    public static Biquad LowPass(double hz, double q, int sr)
    {
        double w = W(hz, sr), c = Math.Cos(w), al = Math.Sin(w) / (2 * q);
        var b = new Biquad();
        b.Set((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + al, -2 * c, 1 - al);
        return b;
    }

    public static Biquad HighPass(double hz, double q, int sr)
    {
        double w = W(hz, sr), c = Math.Cos(w), al = Math.Sin(w) / (2 * q);
        var b = new Biquad();
        b.Set((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + al, -2 * c, 1 - al);
        return b;
    }

    public static Biquad LowShelf(double hz, double db, int sr)
    {
        double a = Math.Pow(10, db / 40), w = W(hz, sr), c = Math.Cos(w), al = Math.Sin(w) / 2 * Math.Sqrt(2), sq = 2 * Math.Sqrt(a) * al;
        var b = new Biquad();
        b.Set(a * (a + 1 - (a - 1) * c + sq), 2 * a * (a - 1 - (a + 1) * c), a * (a + 1 - (a - 1) * c - sq),
              a + 1 + (a - 1) * c + sq, -2 * (a - 1 + (a + 1) * c), a + 1 + (a - 1) * c - sq);
        return b;
    }

    public static Biquad HighShelf(double hz, double db, int sr)
    {
        double a = Math.Pow(10, db / 40), w = W(hz, sr), c = Math.Cos(w), al = Math.Sin(w) / 2 * Math.Sqrt(2), sq = 2 * Math.Sqrt(a) * al;
        var b = new Biquad();
        b.Set(a * (a + 1 + (a - 1) * c + sq), -2 * a * (a - 1 + (a + 1) * c), a * (a + 1 + (a - 1) * c - sq),
              a + 1 - (a - 1) * c + sq, 2 * (a - 1 - (a + 1) * c), a + 1 - (a - 1) * c - sq);
        return b;
    }
}

/// <summary>Send effects and master dynamics of the extended mix path. All of them are deterministic.</summary>
static class Effects
{
    // ------------------------------------------------------------------ reverb

    /// <summary>
    /// Stereo reverb: pre-delay, input high-pass, four series all-pass diffusers per side and an 8-line feedback delay
    /// network (Householder matrix) with damping and slowly modulated delay lengths. Returns the wet signal in place.
    /// </summary>
    /// <param name="level">Per-control-frame return level (length &gt;= frames / frameLen + 2).</param>
    public static void Reverb(float[] l, float[] r, int sr, ReverbSettings rs, double[] level, int frameLen)
    {
        int n = l.Length;
        double size = C(rs.Size, 0, 1, 0.6), decay = C(rs.DecaySeconds, 0.1, 20, 2.2), damp = C(rs.Damping, 0, 1, 0.5);
        double scale = (0.45 + 1.05 * size) * sr / 44100.0;
        int[] baseLen = { 1087, 1283, 1447, 1663, 1871, 2053, 2281, 2503 };
        const int N = 8;
        var len = new double[N]; var buf = new float[N][]; var gain = new double[N]; var lp = new double[N];
        var modPh = new double[N]; var modInc = new double[N];
        int mask = 8191;
        for (int i = 0; i < N; i++)
        {
            len[i] = baseLen[i] * scale;
            buf[i] = new float[mask + 1];
            gain[i] = Math.Pow(10, -3.0 * len[i] / (decay * sr));
            modPh[i] = i / (double)N;
            modInc[i] = (0.11 + 0.07 * i) / sr;
        }
        double dampK = 1 - 0.75 * damp * damp - 0.1 * damp; // feedback low-pass coefficient (1 = no damping)
        double modDepth = 3 + 5 * size;

        int pre = (int)(C(rs.PreDelayMs, 0, 250, 15) / 1000.0 * sr);
        var preL = new float[pre + 1]; var preR = new float[pre + 1];
        int prePos = 0;
        double hpK = rs.LowCutHz > 0 ? 1 - Math.Exp(-2 * Math.PI * C(rs.LowCutHz, 10, 2000, 150) / sr) : 0;
        double hpL = 0, hpR = 0;

        // input diffusion all-passes
        int[] apLen = { 142, 107, 379, 277 };
        var apL = new float[4][]; var apR = new float[4][]; var apPos = new int[4];
        for (int i = 0; i < 4; i++)
        {
            int al = Math.Max(8, (int)(apLen[i] * sr / 44100.0));
            apL[i] = new float[al]; apR[i] = new float[al + 23]; // slightly different right side decorrelates the channels
        }
        var apPosR = new int[4];
        int w = 0;
        var x = new double[N];

        for (int s = 0; s < n; s++)
        {
            double inL = l[s], inR = r[s];
            if (pre > 0)
            {
                double dl = preL[prePos], dr = preR[prePos];
                preL[prePos] = (float)inL; preR[prePos] = (float)inR;
                if (++prePos >= pre) prePos = 0;
                inL = dl; inR = dr;
            }
            if (hpK > 0)
            {
                hpL += hpK * (inL - hpL); hpR += hpK * (inR - hpR);
                inL -= hpL; inR -= hpR;
            }
            for (int i = 0; i < 4; i++)
            {
                const double g = 0.6;
                var bl = apL[i]; int pl = apPos[i];
                double d = bl[pl], v = inL + d * g;
                bl[pl] = (float)v; inL = d - v * g;
                if (++pl >= bl.Length) pl = 0;
                apPos[i] = pl;
                var br = apR[i]; int pr = apPosR[i];
                d = br[pr]; v = inR + d * g;
                br[pr] = (float)v; inR = d - v * g;
                if (++pr >= br.Length) pr = 0;
                apPosR[i] = pr;
            }

            double sum = 0;
            for (int i = 0; i < N; i++)
            {
                double ph = modPh[i] += modInc[i];
                if (ph >= 1) modPh[i] = ph -= 1;
                double tri = ph < 0.5 ? 4 * ph - 1 : 3 - 4 * ph;
                double d = len[i] + tri * modDepth;
                int di = (int)d; double fr = d - di;
                var b = buf[i];
                double y = b[(w - di) & mask] * (1 - fr) + b[(w - di - 1) & mask] * fr;
                lp[i] += dampK * (y - lp[i]);
                x[i] = lp[i];
                sum += lp[i];
            }
            sum *= 2.0 / N;
            double outL = 0, outR = 0;
            for (int i = 0; i < N; i++)
            {
                double fb = (x[i] - sum) * gain[i] + ((i & 1) == 0 ? inL : inR) * 0.5;
                if (!(Math.Abs(fb) < 1e6)) fb = 0; // never let a runaway or NaN circulate
                buf[i][w] = (float)fb;
                // decorrelated output taps
                if ((i & 2) == 0) outL += (i & 1) == 0 ? x[i] : -x[i]; else outR += (i & 1) == 0 ? x[i] : -x[i];
            }
            w = (w + 1) & mask;

            int fi = s / frameLen; double ft = (s - fi * frameLen) / (double)frameLen;
            double lev = level[fi] + (level[fi + 1] - level[fi]) * ft;
            l[s] = (float)(outL * 0.6 * lev);
            r[s] = (float)(outR * 0.6 * lev);
        }
    }

    // ------------------------------------------------------------------ delay

    /// <summary>Stereo feedback delay (optionally ping-pong) with a band-limited feedback path. Wet signal in place.</summary>
    public static void Delay(float[] l, float[] r, int sr, DelaySettings ds, double stepSeconds, double[] level, double[] feedback, int frameLen)
    {
        int n = l.Length;
        double sec = ds.TimeMs > 0 ? C(ds.TimeMs, 1, 4000, 300) / 1000.0 : C(ds.TimeSteps, 0.01, 64, 3) * stepSeconds;
        int d = (int)Math.Clamp(Math.Round(sec * sr), 1, 4 * sr);
        var bl = new float[d]; var br = new float[d];
        double hpK = ds.LowCutHz > 0 ? 1 - Math.Exp(-2 * Math.PI * C(ds.LowCutHz, 10, 5000, 200) / sr) : 0;
        double lpK = ds.HighCutHz > 0 ? 1 - Math.Exp(-2 * Math.PI * C(ds.HighCutHz, 200, sr * 0.45, 6000) / sr) : 1;
        double hl = 0, hr = 0, ll = 0, lr = 0;
        bool pp = ds.PingPong;
        int pos = 0;
        for (int s = 0; s < n; s++)
        {
            int fi = s / frameLen; double ft = (s - fi * frameLen) / (double)frameLen;
            double lev = level[fi] + (level[fi + 1] - level[fi]) * ft;
            double fb = feedback[fi] + (feedback[fi + 1] - feedback[fi]) * ft;
            double dl = bl[pos], dr = br[pos];
            // filtered feedback
            double fl = dl, fr = dr;
            ll += lpK * (fl - ll); lr += lpK * (fr - lr);
            fl = ll; fr = lr;
            if (hpK > 0) { hl += hpK * (fl - hl); hr += hpK * (fr - hr); fl -= hl; fr -= hr; }
            double inL = l[s], inR = r[s];
            if (pp)
            {
                bl[pos] = (float)((inL + inR) * 0.5 + fr * fb); // input enters on the left, repeats bounce right / left
                br[pos] = (float)(fl * fb);
            }
            else
            {
                bl[pos] = (float)(inL + fl * fb);
                br[pos] = (float)(inR + fr * fb);
            }
            if (++pos >= d) pos = 0;
            l[s] = (float)(dl * lev);
            r[s] = (float)(dr * lev);
        }
    }

    // ------------------------------------------------------------------ chorus

    /// <summary>Stereo multi-tap chorus. Wet signal in place.</summary>
    public static void Chorus(float[] l, float[] r, int sr, ChorusSettings cs, double[] level, int frameLen)
    {
        int n = l.Length, voices = Math.Clamp(cs.Voices, 1, 4);
        double rate = C(cs.RateHz, 0.01, 10, 0.6), depth = C(cs.DepthMs, 0, 10, 3) / 1000.0 * sr, baseDelay = 0.012 * sr + depth;
        const int mask = 4095;
        var bl = new float[mask + 1]; var br = new float[mask + 1];
        int w = 0;
        double ph = 0, inc = rate / sr, norm = 1.0 / Math.Sqrt(voices);
        for (int s = 0; s < n; s++)
        {
            bl[w] = l[s]; br[w] = r[s];
            double ol = 0, or = 0;
            for (int v = 0; v < voices; v++)
            {
                double p = ph + v / (double)voices;
                double ml = Math.Sin(2 * Math.PI * p), mr = Math.Sin(2 * Math.PI * (p + 0.25 + 0.5 / voices));
                double dL = baseDelay * (1 + 0.15 * v) + ml * depth, dR = baseDelay * (1 + 0.15 * v) + mr * depth;
                int i = (int)dL; double f = dL - i;
                ol += bl[(w - i) & mask] * (1 - f) + bl[(w - i - 1) & mask] * f;
                i = (int)dR; f = dR - i;
                or += br[(w - i) & mask] * (1 - f) + br[(w - i - 1) & mask] * f;
            }
            w = (w + 1) & mask;
            ph += inc;
            if (ph >= 1) ph -= 1;
            int fi = s / frameLen; double ft = (s - fi * frameLen) / (double)frameLen;
            double lev = (level[fi] + (level[fi + 1] - level[fi]) * ft) * norm;
            l[s] = (float)(ol * lev);
            r[s] = (float)(or * lev);
        }
    }

    // ------------------------------------------------------------------ master dynamics

    /// <summary>Stereo-linked feed-forward compressor with a 6 dB soft knee, on an interleaved buffer.</summary>
    /// <returns>Largest gain reduction in dB (positive).</returns>
    public static double Compressor(float[] s, int sr, CompressorSettings cs)
    {
        double thr = C(cs.ThresholdDb, -60, 0, -14), ratio = C(cs.Ratio, 1, 20, 3), knee = 6;
        double atk = Math.Exp(-1.0 / (C(cs.AttackMs, 0.1, 500, 15) / 1000.0 * sr)), rel = Math.Exp(-1.0 / (C(cs.ReleaseMs, 5, 3000, 180) / 1000.0 * sr));
        double makeup = Math.Pow(10, C(cs.MakeupDb, -12, 24, 0) / 20), slope = 1 - 1 / ratio;
        double env = 0, maxGr = 0;
        for (int i = 0; i + 1 < s.Length; i += 2)
        {
            double a = Math.Max(Math.Abs(s[i]), Math.Abs(s[i + 1]));
            double db = a > 1e-6 ? 20 * Math.Log10(a) : -120;
            double over = db - thr, gr;
            if (over <= -knee / 2) gr = 0;
            else if (over >= knee / 2) gr = over * slope;
            else gr = slope * (over + knee / 2) * (over + knee / 2) / (2 * knee);
            env = gr > env ? atk * env + (1 - atk) * gr : rel * env + (1 - rel) * gr;
            if (env > maxGr) maxGr = env;
            double g = Math.Pow(10, -env / 20) * makeup;
            s[i] = (float)(s[i] * g);
            s[i + 1] = (float)(s[i + 1] * g);
        }
        return maxGr;
    }

    /// <summary>
    /// Look-ahead brick-wall limiter on an interleaved buffer (stereo-linked, 5 ms look-ahead, latency compensated):
    /// no sample leaves above the ceiling, and the gain moves smoothly so nothing is clipped.
    /// </summary>
    /// <returns>Largest gain reduction in dB (positive).</returns>
    public static double Limiter(float[] s, int sr, LimiterSettings ls)
    {
        int n = s.Length / 2;
        if (n == 0) return 0;
        double ceiling = Math.Pow(10, C(ls.CeilingDb, -12, 0, -0.3) / 20);
        int look = Math.Max(1, (int)(0.005 * sr));
        double rel = 1 - Math.Exp(-1.0 / (C(ls.ReleaseMs, 10, 2000, 120) / 1000.0 * sr));

        // required gain with release smoothing (instant fall, slow recovery)
        var e = new float[n];
        double cur = 1, min = 1;
        for (int i = 0; i < n; i++)
        {
            double a = Math.Max(Math.Abs(s[2 * i]), Math.Abs(s[2 * i + 1]));
            double g = a > ceiling ? ceiling / a : 1;
            cur = g < cur ? g : Math.Min(g, cur + (1 - cur) * rel);
            e[i] = (float)cur;
            if (cur < min) min = cur;
        }
        if (min >= 1) return 0;

        // m[i] = min(e[i .. i+look]) via a monotonic queue, then a moving average over [i-look .. i] of m:
        // every averaged window contains e[i], so the applied gain never exceeds the required gain
        var m = new float[n];
        var q = new int[n];
        int head = 0, tail = 0;
        for (int i = n - 1; i >= 0; i--)
        {
            while (tail > head && e[q[tail - 1]] >= e[i]) tail--;
            q[tail++] = i;
            while (q[head] > i + look) head++;
            m[i] = e[q[head]];
        }
        double acc = 0;
        // window [i-look, i] clamped at the start by repeating m[0]
        for (int k = 0; k <= look; k++) acc += m[0];
        for (int i = 0; i < n; i++)
        {
            if (i > 0) acc += m[i] - m[Math.Max(0, i - look - 1)];
            double g = Math.Min(acc / (look + 1), e[i]);
            s[2 * i] = (float)(s[2 * i] * g);
            s[2 * i + 1] = (float)(s[2 * i + 1] * g);
        }
        return -20 * Math.Log10(Math.Max(min, 1e-9));
    }
}
