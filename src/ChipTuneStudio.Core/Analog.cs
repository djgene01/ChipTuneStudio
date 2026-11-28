using static ChipTuneStudio.Core.SynthFeatures;

namespace ChipTuneStudio.Core;

/// <summary>
/// Oscillator section of the analog-style voice: up to three band-limited oscillators (per unison copy) with hard
/// sync (osc 2 slaved to osc 1), ring modulation, white noise, a pitch envelope and per-note drift. The filter and
/// the amplitude envelope are applied by SynthVoice afterwards.
/// </summary>
sealed class AnalogBank
{
    const int Ctl = 16; // pitch-envelope control interval in samples
    readonly double _sr;
    readonly double[] _ph = new double[21], _dr = new double[21], _pend = new double[7];
    readonly bool[] _reset = new bool[7];
    readonly double[] _uRatio = new double[7], _uL = new double[7], _uR = new double[7];
    readonly int[] _wave = new int[3];
    readonly double[] _ratio = new double[3], _level = new double[3], _pw = new double[3];
    int _nOsc, _nU, _target, _cnt;
    bool _sync, _stereo;
    double _ring, _noise, _gain, _pe, _peK, _peAmt, _pm = 1, _pmStep, _pwm, _pwmT;
    uint _rng, _hits;

    public AnalogBank(double sampleRate) { _sr = sampleRate; }

    /// <summary>True if the unison copies are spread across the stereo field.</summary>
    public bool Stereo => _stereo;

    double Rand()
    {
        uint x = _rng;
        x ^= x << 13; x ^= x >> 17; x ^= x << 5;
        _rng = x;
        return (int)x / 2147483648.0;
    }

    public void NoteOn(AnalogPatch p, UnisonSettings? u, int pitch)
    {
        var oscs = p.Oscillators ?? new List<AnalogOsc>();
        _nOsc = Math.Min(3, oscs.Count);
        double sum = 0;
        for (int k = 0; k < _nOsc; k++)
        {
            var o = oscs[k] ?? new AnalogOsc { Level = 0 };
            _wave[k] = (o.Wave ?? "").ToLowerInvariant() switch { "pulse" or "square" => 1, "triangle" => 2, "sine" => 3, _ => 0 };
            _ratio[k] = Math.Pow(2, Math.Clamp(o.Octave, -4, 4) + Math.Clamp(o.Semitones, -24, 24) / 12.0 + C(o.Cents, -100, 100, 0) / 1200.0);
            _level[k] = C(o.Level, 0, 1, 1);
            _pw[k] = C(o.PulseWidth, 5, 95, 50) / 100.0;
            sum += _level[k];
        }
        _sync = p.Sync && _nOsc >= 2;
        _ring = _nOsc >= 2 ? C(p.RingLevel, 0, 1, 0) : 0;
        _noise = C(p.NoiseLevel, 0, 1, 0);
        sum += _ring + _noise * 0.7;

        int n = u != null ? Math.Clamp(u.Voices, 1, 7) : 1;
        double detune = C(u?.DetuneCents ?? 12, 0, 100, 12), spread = C(u?.Spread ?? 0.5, 0, 1, 0);
        _nU = n;
        _stereo = n > 1 && spread > 0;
        _rng = (uint)((pitch + 1) * 0x9E3779B1u + ++_hits * 0x85EBCA6Bu) | 1u;
        double drift = C(p.Drift, 0, 1, 0);
        for (int i = 0; i < n; i++)
        {
            double d = n == 1 ? 0 : 2.0 * i / (n - 1) - 1;
            _uRatio[i] = Math.Pow(2, d * detune / 1200.0);
            double pan = d * spread;
            _uL[i] = Math.Min(1, 1 - pan); _uR[i] = Math.Min(1, 1 + pan);
            _pend[i] = 0; _reset[i] = false;
            for (int k = 0; k < 3; k++)
            {
                int j = i * 3 + k;
                _dr[j] = drift > 0 ? Math.Pow(2, Rand() * 8 * drift / 1200.0) : 1;
                double ph;
                if (n > 1) { ph = 0.137 + j * 0.6180339887; ph -= Math.Floor(ph); }       // free-running unison copies
                else if (drift > 0 && k > 0) ph = Math.Abs(Rand());                           // drifting oscillators are never phase-locked
                else ph = k < _nOsc && _wave[k] == 2 ? 0.25 : 0;                              // clean start at the zero crossing
                _ph[j] = ph;
            }
        }

        _peAmt = C(p.PitchEnvAmount, -48, 48, 0);
        _peK = Math.Exp(-Ctl * 1000.0 / (_sr * Math.Clamp(p.PitchEnvDecayMs, 1, 10000)));
        _target = (p.PitchEnvTarget ?? "").ToLowerInvariant() switch { "osc2" => 2, "osc3" => 3, _ => 0 };
        _pe = 1;
        _pm = _peAmt != 0 ? Math.Pow(2, _peAmt / 12.0) : 1;
        _pmStep = 0; _cnt = Ctl;
        _gain = 0.9 / Math.Sqrt(Math.Max(1, sum));
        _pwm = _pwmT = 0;
    }

    /// <summary>Pulse-width modulation offset (-0.45..0.45 of a cycle), set once per driver frame.</summary>
    public void SetPwm(double offset, bool first)
    {
        _pwmT = C(offset, -0.45, 0.45, 0);
        if (first) _pwm = _pwmT;
    }

    static double Blep(double t, double dt)
    {
        if (t < dt) { t /= dt; return t + t - t * t - 1; }
        if (t > 1 - dt) { t = (t - 1) / dt; return t * t + t + t + 1; }
        return 0;
    }

    static double Naive(int w, double ph, double pw) => w switch
    {
        0 => 2 * ph - 1,
        1 => (ph < pw ? 1 : -1) - (2 * pw - 1),
        2 => 1 - 4 * Math.Abs(ph - 0.5),
        _ => Math.Sin(2 * Math.PI * ph),
    };

    /// <param name="afterSync">The oscillator was just reset by hard sync: its own wrap correction must not fire.</param>
    static double Osc(int w, double ph, double inc, double pw, bool afterSync)
    {
        switch (w)
        {
            case 0: return 2 * ph - 1 - (afterSync && ph < inc ? 0 : Blep(ph, inc));
            case 1:
            {
                double t2 = ph - pw;
                if (t2 < 0) t2 += 1;
                return (ph < pw ? 1 : -1) - (2 * pw - 1) + (afterSync && ph < inc ? 0 : Blep(ph, inc)) - Blep(t2, inc);
            }
            case 2: return 1 - 4 * Math.Abs(ph - 0.5);
            default: return Math.Sin(2 * Math.PI * ph);
        }
    }

    public void Next(double inc, out double l, out double r)
    {
        if (--_cnt <= 0)
        {
            _cnt = Ctl;
            if (_peAmt != 0)
            {
                _pe *= _peK;
                _pmStep = (Math.Pow(2, _peAmt * _pe / 12.0) - _pm) / Ctl;
            }
        }
        _pm += _pmStep;
        _pwm += (_pwmT - _pwm) * 0.004;
        double pmAll = _target == 0 ? _pm : 1, pm2 = _target is 0 or 2 ? _pm : 1, pm3 = _target is 0 or 3 ? _pm : 1;
        double al = 0, ar = 0;
        for (int u = 0; u < _nU; u++)
        {
            double b = inc * _uRatio[u], mix = 0, v0 = 0;
            bool wrap = false;
            double frac = 0;
            int j = u * 3;
            if (_nOsc > 0)
            {
                double i0 = Math.Min(b * _ratio[0] * _dr[j] * pmAll, 0.45), ph = _ph[j];
                v0 = Osc(_wave[0], ph, i0, Math.Clamp(_pw[0] + _pwm, 0.03, 0.97), false);
                if (ph + i0 >= 1) { wrap = true; frac = (1 - ph) / i0; }
                ph += i0;
                if (ph >= 1) ph -= 1;
                _ph[j] = ph;
                mix = v0 * _level[0];
            }
            if (_nOsc > 1)
            {
                double i1 = Math.Min(b * _ratio[1] * _dr[j + 1] * pm2, 0.45), ph = _ph[j + 1], pw = Math.Clamp(_pw[1] + _pwm, 0.03, 0.97);
                double v1 = Osc(_wave[1], ph, i1, pw, _reset[u]) + _pend[u];
                _pend[u] = 0;
                if (_sync && wrap)
                {
                    // band-limit the jump the reset causes: half of the correction now, half on the next sample
                    double tau = 1 - frac, pr = ph + i1 * frac;
                    pr -= Math.Floor(pr);
                    double h = Naive(_wave[1], 0, pw) - Naive(_wave[1], pr, pw);
                    v1 += h * tau * tau * 0.5;
                    _pend[u] = -h * (1 - tau) * (1 - tau) * 0.5;
                    ph = i1 * tau;
                    _reset[u] = true;
                }
                else
                {
                    ph += i1;
                    if (ph >= 1) ph -= 1;
                    _reset[u] = false;
                }
                _ph[j + 1] = ph;
                mix += v1 * _level[1] + _ring * v0 * v1;
            }
            if (_nOsc > 2)
            {
                double i2 = Math.Min(b * _ratio[2] * _dr[j + 2] * pm3, 0.45), ph = _ph[j + 2];
                mix += Osc(_wave[2], ph, i2, Math.Clamp(_pw[2] + _pwm, 0.03, 0.97), false) * _level[2];
                ph += i2;
                if (ph >= 1) ph -= 1;
                _ph[j + 2] = ph;
            }
            if (_stereo) { al += mix * _uL[u]; ar += mix * _uR[u]; }
            else al += mix;
        }
        double g = _gain / Math.Sqrt(_nU);
        al *= g;
        ar = _stereo ? ar * g : al;
        if (_noise > 0)
        {
            double nz = Rand() * _noise * _gain;
            al += nz; ar += nz;
        }
        l = al; r = ar;
    }
}
