using static ChipTuneStudio.Core.SynthFeatures;

namespace ChipTuneStudio.Core;

/// <summary>
/// Synthesised drum-machine voice in the style of the classic analog machines: decaying sine "bridged-T" drums
/// (kick, toms, snare shell), filtered noise (snare, clap, shaker), six detuned square oscillators through band-pass
/// filters (hats, cymbals, cowbell) and short tone bursts (rim, clave). Built from how those circuits work - no samples.
/// Each hit is a one-shot with its own envelopes; Choke() cuts it off quickly.
/// </summary>
public sealed class DrumVoice
{
    struct Bq
    {
        double _b0, _b1, _b2, _a1, _a2, _z1, _z2;

        /// <param name="type">0 = low-pass, 1 = high-pass, 2 = band-pass (0 dB peak).</param>
        public void Set(int type, double f, double q, double sr)
        {
            f = Math.Clamp(f, 20, sr * 0.45);
            double w = 2 * Math.PI * f / sr, cs = Math.Cos(w), al = Math.Sin(w) / (2 * Math.Max(0.1, q)), a0 = 1 + al;
            switch (type)
            {
                case 0: _b0 = (1 - cs) / 2 / a0; _b1 = (1 - cs) / a0; _b2 = _b0; break;
                case 1: _b0 = (1 + cs) / 2 / a0; _b1 = -(1 + cs) / a0; _b2 = _b0; break;
                default: _b0 = al / a0; _b1 = 0; _b2 = -al / a0; break;
            }
            _a1 = -2 * cs / a0; _a2 = (1 - al) / a0;
            _z1 = _z2 = 0;
        }

        public double Run(double x)
        {
            double y = _b0 * x + _z1;
            _z1 = _b1 * x - _a1 * y + _z2;
            _z2 = _b2 * x - _a2 * y;
            return y;
        }
    }

    static readonly double[] Metal808 = { 205.3, 304.4, 369.6, 522.7, 540.0, 800.0 };
    static readonly double[] Metal909 = { 317.0, 465.0, 552.0, 713.0, 820.0, 1093.0 };

    readonly double _sr;
    readonly double[] _mPh = new double[6], _mInc = new double[6];
    int _type, _t, _life, _gap, _atk;
    bool _nine, _first, _choking;
    uint _rng, _hits;
    double _vol, _volT, _choke, _chokeK, _gain, _drive, _driveNorm;
    double _phA, _phB, _fA, _fB, _aA, _kA, _aB, _kB, _pe, _pK, _pAmt, _nA, _nK, _cA, _cK, _lowLvl, _highLvl, _noiseMix, _tail, _tailK;
    Bq _f1, _f2, _f3;

    public DrumVoice(double sampleRate)
    {
        _sr = sampleRate;
        _chokeK = Math.Exp(-1 / (0.004 * sampleRate));
    }

    public bool IsSilent => _t >= _life || (_choking && _choke < 1e-4);

    double K(double seconds) => Math.Exp(-1 / (Math.Max(1e-4, seconds) * _sr));
    static double Map(double x, double lo, double hi) => lo * Math.Pow(hi / lo, x);

    double Noise()
    {
        uint x = _rng;
        x ^= x << 13; x ^= x >> 17; x ^= x << 5;
        _rng = x;
        return (int)x / 2147483648.0;
    }

    /// <param name="semis">Semitones the note is above the instrument's defaultNote (re-tunes the drum).</param>
    public void NoteOn(DrumPatch p, double semis)
    {
        _type = Math.Max(0, Array.IndexOf(DrumTypes, (p.Type ?? "").ToLowerInvariant()));
        _nine = string.Equals(p.Style, "909", StringComparison.OrdinalIgnoreCase);
        double r = Math.Pow(2, Math.Clamp(C(p.Tune, -24, 24, 0) + (double.IsFinite(semis) ? semis : 0), -48, 48) / 12.0);
        double decay = C(p.Decay, 0, 1, 0.5), tone = C(p.Tone, 0, 1, 0.5), snap = C(p.Snap, 0, 1, 0.5), drive = C(p.Drive, 0, 1, 0);
        _rng = (uint)(0x2545F491u * (uint)(_type + 3) + ++_hits * 0x9E3779B1u) | 1u;
        _t = 0; _first = true; _choking = false; _choke = 1; _vol = 0; _volT = 0;
        _phA = _phB = 0; _pe = 1; _pAmt = 0; _pK = 1;
        _aA = _aB = _nA = _cA = 0; _kA = _kB = _nK = _cK = 1;
        _lowLvl = _highLvl = _noiseMix = _tail = 0; _tailK = 1; _gap = 0; _atk = 0;
        _drive = drive > 0 ? 1 + 5 * drive : 0;
        _driveNorm = drive > 0 ? 1 / Math.Tanh(_drive) : 1;
        double longest; // slowest envelope time constant in seconds

        switch (_type)
        {
            case 0: // kick
                if (!_nine)
                {
                    _fA = 49 * r; _pAmt = 1.0 + 3.5 * snap; _pK = K(0.007);
                    longest = Map(decay, 0.06, 0.55);
                    _cA = 0.12 + 0.4 * tone; _cK = K(0.0012);
                    _gain = 0.95;
                }
                else
                {
                    _fA = 54 * r; _pAmt = 2.5 + 7 * snap; _pK = K(0.022);
                    longest = Map(decay, 0.05, 0.38);
                    _nA = 0.1 + 0.5 * tone; _nK = K(0.006); _f1.Set(0, 3500, 0.7, _sr);
                    _cA = 0.25; _cK = K(0.0008);
                    _gain = 0.9;
                }
                _aA = 1; _kA = K(longest);
                break;

            case 1: // snare
                if (!_nine)
                {
                    _fA = 178 * r; _fB = 331 * r; _pAmt = 0.35; _pK = K(0.008);
                    _aA = 0.8 * (1 - 0.4 * tone); _aB = 0.35 + 0.4 * tone; _kA = K(0.055); _kB = K(0.035);
                    longest = Map(decay, 0.025, 0.18);
                    _nA = 0.2 + 0.85 * snap;
                    _f1.Set(1, 1500 + 2500 * tone, 0.7, _sr); _f2.Set(0, 9000, 0.7, _sr);
                    _gain = 0.65;
                }
                else
                {
                    _fA = 185 * r; _fB = _fA * 1.62; _pAmt = 1.0; _pK = K(0.011);
                    _aA = 0.8; _aB = 0.45; _kA = K(0.05); _kB = K(0.03);
                    longest = Map(decay, 0.03, 0.2);
                    _nA = 0.3 + 0.9 * snap;
                    _f1.Set(1, 700 + 1800 * tone, 0.7, _sr); _f2.Set(0, 11000, 0.7, _sr);
                    _gain = 0.62;
                }
                _nK = K(longest);
                longest = Math.Max(longest, 0.055);
                break;

            case 2: // clap
                _f1.Set(2, (_nine ? 1300 : 1050) * r * (0.75 + 0.6 * tone), _nine ? 1.4 : 2.0, _sr);
                _f2.Set(1, _nine ? 800 : 500, 0.7, _sr);
                _gap = Math.Max(1, (int)((0.007 + 0.007 * (1 - snap)) * _sr));
                _aA = 1; _kA = K(0.0035);
                longest = Map(decay, 0.02, 0.2);
                _tail = 0.8; _tailK = K(longest);
                _gain = _nine ? 2.3 : 2.8;
                break;

            case 3: // rim
                if (!_nine) { _fA = 455 * r; _fB = 1667 * r; _aA = 0.6; _aB = 0.5; }
                else { _fA = 500 * r; _fB = 1000 * r; _aA = 0.55; _aB = 0.45; _nA = 0.4; _nK = K(0.003); _f2.Set(2, 2500 * r, 1.2, _sr); }
                longest = Map(decay, 0.003, 0.014);
                _kA = K(longest); _kB = K(longest * 0.7);
                _cA = 0.3 + 0.4 * tone; _cK = K(0.0006);
                _f1.Set(1, 350, 0.7, _sr);
                _gain = 0.9;
                break;

            case 4: case 5: case 9: case 10: // hat, open hat, crash, ride: six detuned squares through two band-passes
            {
                var fr = _nine ? Metal909 : Metal808;
                for (int i = 0; i < 6; i++) { _mInc[i] = Math.Min(fr[i] * r / _sr, 0.45); _mPh[i] = i * 0.173; }
                _f1.Set(2, 3440 * r, 3, _sr); _f2.Set(2, 7100 * r, 3, _sr);
                _noiseMix = snap * (_nine ? 0.9 : 0.5);
                if (_type == 4)
                {
                    longest = Map(decay, 0.006, 0.045);
                    _lowLvl = 0.2; _highLvl = 1; _f3.Set(1, 5500 + 4000 * tone, 0.7, _sr); _gain = _nine ? 6.5 : 13;
                    _kA = _kB = K(longest);
                }
                else if (_type == 5)
                {
                    longest = Map(decay, 0.07, 0.5);
                    _lowLvl = 0.25; _highLvl = 1; _f3.Set(1, 5000 + 4000 * tone, 0.7, _sr); _gain = _nine ? 5 : 8.5;
                    _kA = _kB = K(longest);
                }
                else if (_type == 9)
                {
                    longest = Map(decay, 0.15, 0.9);
                    _lowLvl = 0.8; _highLvl = 1; _f3.Set(1, 2500 + 3000 * tone, 0.7, _sr); _gain = _nine ? 2.4 : 4.8;
                    _kA = K(longest * 0.5); _kB = K(longest);
                    _noiseMix *= 1.3;
                }
                else
                {
                    longest = Map(decay, 0.12, 0.7);
                    _lowLvl = 0.5; _highLvl = 0.9; _f3.Set(1, 3500 + 2500 * tone, 0.7, _sr); _gain = 2.2;
                    _kA = _kB = K(longest);
                    _cA = 2.0; _cK = K(0.012); // the "ping" of the stick
                }
                _aA = _aB = 1;
                break;
            }

            case 6: // tom
                _fA = 110 * r;
                if (!_nine)
                {
                    _pAmt = 0.25 + 0.5 * snap; _pK = K(0.03);
                    longest = Map(decay, 0.05, 0.3);
                    _nA = 0.03 + 0.08 * tone; _nK = K(0.08); _f1.Set(0, 700, 0.7, _sr);
                }
                else
                {
                    _pAmt = 0.6 + 1.2 * snap; _pK = K(0.02);
                    longest = Map(decay, 0.045, 0.27);
                    _nA = 0.04 + 0.1 * tone; _nK = K(0.012); _f1.Set(0, 2500, 0.7, _sr);
                }
                _aA = 1; _kA = K(longest);
                longest = Math.Max(longest, 0.08);
                _gain = 0.9;
                break;

            case 7: // cowbell
                _mInc[0] = Math.Min(540 * r / _sr, 0.45); _mInc[1] = Math.Min(800 * r / _sr, 0.45);
                _mPh[0] = 0; _mPh[1] = 0.31;
                _f1.Set(2, 2640 * r * (0.7 + 0.6 * tone), 1.2, _sr);
                longest = Map(decay, 0.03, 0.25);
                _aA = 0.65; _kA = K(0.012); _aB = 0.35; _kB = K(longest);
                _gain = 1.2;
                break;

            case 8: // clave
                _fA = (_nine ? 1750 : 2500) * r;
                longest = Map(decay, 0.008, 0.05);
                _aA = 1; _kA = K(longest);
                _cA = 0.2 * tone; _cK = K(0.0005);
                _gain = 0.7;
                break;

            case 12: // conga / bongo: a tuned skin with a slap
                _fA = 200 * r; _fB = _fA * 1.6; _pAmt = 0.15 + 0.25 * snap; _pK = K(0.012);
                longest = Map(decay, 0.03, 0.22);
                _aA = 0.9; _kA = K(longest); _aB = 0.25; _kB = K(longest * 0.5);
                _nA = 0.1 + 0.5 * snap; _nK = K(0.004); _f1.Set(2, 1800 * (0.7 + 0.6 * tone), 1, _sr);
                _gain = 0.9;
                break;

            case 13: // timbale: a brighter, ringing skin with a stick click
                _fA = 330 * r; _fB = _fA * 1.47; _pAmt = 0.08; _pK = K(0.01);
                longest = Map(decay, 0.04, 0.3);
                _aA = 0.8; _kA = K(longest); _aB = 0.5; _kB = K(longest * 0.6);
                _nA = 0.35 + 0.3 * snap; _nK = K(0.006); _f1.Set(1, 2000 + 3000 * tone, 0.7, _sr);
                _gain = 0.8;
                break;

            case 14: // tambourine / jingles: high metallic squares and noise with a shaken tail
                for (int i = 0; i < 6; i++) { _mInc[i] = Math.Min(Metal808[i] * 1.9 * r / _sr, 0.45); _mPh[i] = i * 0.173; }
                _f2.Set(2, 8200 * r, 2, _sr); _f1.Set(1, 6000 + 3000 * tone, 0.7, _sr);
                longest = Map(decay, 0.03, 0.18);
                _aA = 1; _kA = K(0.008); _aB = 0.55; _kB = K(longest);
                _noiseMix = 0.4 + 0.6 * snap; _fA = 34;
                _gain = 5;
                break;

            case 15: // triangle / bell tree: three high inharmonic sines
                _fA = 4200 * r; _fB = _fA * 1.53; _mInc[0] = Math.Min(_fA * 2.31 / _sr, 0.45); _mPh[0] = 0;
                longest = Map(decay, 0.04, 0.9);
                _aA = 0.6; _kA = K(longest); _aB = 0.4; _kB = K(longest * 0.8); _nA = 0.25; _nK = K(longest * 0.5);
                _cA = 0.05 + 0.15 * tone; _cK = K(0.0005);
                _gain = 0.6;
                break;

            case 16: // whistle: a trilled sine with breath noise, held for the decay time
                _fA = 2350 * r; _fB = 24; _pAmt = 0.02 + 0.05 * snap;
                _atk = Math.Max(1, (int)(0.004 * _sr)); _gap = (int)(Map(decay, 0.06, 0.4) * _sr);
                longest = 0.012;
                _aA = 1; _kA = K(longest); _nA = 0.06 + 0.1 * tone; _f1.Set(2, _fA, 3, _sr);
                _gain = 0.72;
                break;

            case 17: // guiro: band-passed noise scraped over a ratchet
                _f1.Set(2, 3500 * r * (0.7 + 0.6 * tone), 2, _sr); _fA = 45 + 40 * snap;
                _atk = Math.Max(1, (int)(0.003 * _sr)); _gap = (int)(Map(decay, 0.06, 0.45) * _sr);
                longest = 0.01;
                _aA = 1; _kA = K(longest);
                _gain = 1.6;
                break;

            case 18: // cuica: a nasal tone whose pitch slides (snap above 0.5 = up, below = down)
                _fA = 480 * r; _pAmt = snap >= 0.5 ? 0.5 : -0.3; _pK = K(Map(decay, 0.03, 0.12));
                longest = Map(decay, 0.06, 0.3);
                _aA = 1; _kA = K(longest); _atk = Math.Max(1, (int)(0.006 * _sr));
                _gain = 1.05;
                break;

            case 19: // vibraslap: a slowing rattle
                _f1.Set(2, 2800 * r * (0.8 + 0.4 * tone), 3, _sr); _fA = 30;
                longest = Map(decay, 0.15, 0.7);
                _aA = 1; _kA = K(longest);
                _gain = 2.9;
                break;

            default: // shaker
                _f1.Set(1, 4500 + 4500 * tone, 0.7, _sr);
                _atk = Math.Max(1, (int)((0.002 + 0.010 * (1 - snap)) * _sr));
                longest = Map(decay, 0.01, 0.06);
                _aA = 1; _kA = K(longest);
                _gain = 0.8;
                break;
        }
        _life = (int)((longest * 9.5 + 0.02) * _sr) + _gap * 3 + _atk;
    }

    /// <summary>Per-frame level (note volume and track automation), 0..1.</summary>
    public void Frame(double volume)
    {
        _volT = C(volume, 0, 1, 0);
        if (_first) { _vol = _volT; _first = false; }
    }

    /// <summary>Cut the hit off within a few milliseconds (choke groups).</summary>
    public void Choke() { _choking = true; }

    static double Square(ref double ph, double inc)
    {
        double t2 = ph - 0.5;
        if (t2 < 0) t2 += 1;
        double v = (ph < 0.5 ? 1 : -1) + Blep(ph, inc) - Blep(t2, inc);
        ph += inc;
        if (ph >= 1) ph -= 1;
        return v;
    }

    static double Blep(double t, double dt)
    {
        if (t < dt) { t /= dt; return t + t - t * t - 1; }
        if (t > 1 - dt) { t = (t - 1) / dt; return t * t + t + t + 1; }
        return 0;
    }

    public float Next()
    {
        if (_t >= _life) return 0f;
        const double tau = 2 * Math.PI;
        double s;
        switch (_type)
        {
            case 0:
            {
                _phA += _fA * (1 + _pAmt * _pe) / _sr;
                _pe *= _pK;
                double x = Math.Sin(tau * _phA);
                if (_nine) x = Math.Tanh(1.6 * x) * 1.085;
                s = x * _aA + _cA;
                if (_nine) { s += _f1.Run(Noise()) * _nA; _nA *= _nK; }
                _aA *= _kA; _cA *= _cK;
                break;
            }
            case 1:
            {
                double m = 1 + _pAmt * _pe;
                _pe *= _pK;
                _phA += _fA * m / _sr; _phB += _fB * m / _sr;
                double a, b;
                if (_nine)
                {
                    double pa = _phA - Math.Floor(_phA), pb = _phB - Math.Floor(_phB);
                    a = 4 * Math.Abs(pa - 0.5) - 1; b = 4 * Math.Abs(pb - 0.5) - 1;
                }
                else { a = Math.Sin(tau * _phA); b = Math.Sin(tau * _phB); }
                s = a * _aA + b * _aB + _f2.Run(_f1.Run(Noise())) * _nA;
                _aA *= _kA; _aB *= _kB; _nA *= _nK;
                break;
            }
            case 2:
            {
                double env;
                if (_t < 3 * _gap)
                {
                    if (_t % _gap == 0) _aA = 1;
                    env = _aA; _aA *= _kA;
                }
                else { env = _tail; _tail *= _tailK; }
                s = _f2.Run(_f1.Run(Noise())) * env;
                break;
            }
            case 3:
            {
                _phA += _fA / _sr; _phB += _fB / _sr;
                double pa = _phA - Math.Floor(_phA);
                s = (4 * Math.Abs(pa - 0.5) - 1) * _aA + Math.Sin(tau * _phB) * _aB + _cA;
                if (_nine) { s += _f2.Run(Noise()) * _nA; _nA *= _nK; }
                s = Math.Tanh(2.2 * _f1.Run(s)) * 0.75;
                _aA *= _kA; _aB *= _kB; _cA *= _cK;
                break;
            }
            case 4: case 5: case 9: case 10:
            {
                double m = 0;
                for (int i = 0; i < 6; i++) m += Square(ref _mPh[i], _mInc[i]);
                m = m / 6 + Noise() * _noiseMix * 0.5;
                s = _f3.Run(_f1.Run(m) * _lowLvl * _aA + _f2.Run(m) * _highLvl * _aB) * (1 + _cA);
                _aA *= _kA; _aB *= _kB; _cA *= _cK;
                break;
            }
            case 6:
            {
                _phA += _fA * (1 + _pAmt * _pe) / _sr;
                _pe *= _pK;
                double x = Math.Sin(tau * _phA);
                if (_nine) x = Math.Tanh(1.5 * x) * 1.1;
                s = x * _aA + _f1.Run(Noise()) * _nA;
                _aA *= _kA; _nA *= _nK;
                break;
            }
            case 7:
            {
                double m = (Square(ref _mPh[0], _mInc[0]) + Square(ref _mPh[1], _mInc[1])) * 0.5;
                s = _f1.Run(m) * (_aA + _aB);
                _aA *= _kA; _aB *= _kB;
                break;
            }
            case 8:
            {
                _phA += _fA / _sr;
                s = Math.Sin(tau * _phA) * _aA + _cA;
                _aA *= _kA; _cA *= _cK;
                break;
            }
            case 12: case 13:
            {
                double m = 1 + _pAmt * _pe;
                _pe *= _pK;
                _phA += _fA * m / _sr; _phB += _fB * m / _sr;
                s = Math.Sin(tau * _phA) * _aA + Math.Sin(tau * _phB) * _aB + _f1.Run(Noise()) * _nA;
                _aA *= _kA; _aB *= _kB; _nA *= _nK;
                break;
            }
            case 14:
            {
                double m = 0;
                for (int i = 0; i < 6; i++) m += Square(ref _mPh[i], _mInc[i]);
                m = m / 6 + Noise() * _noiseMix * 0.5;
                double w = 0.6 + 0.4 * Math.Sin(tau * _fA * _t / _sr);
                s = _f1.Run(_f2.Run(m)) * (_aA + _aB * w);
                _aA *= _kA; _aB *= _kB;
                break;
            }
            case 15:
            {
                _phA += _fA / _sr; _phB += _fB / _sr; _mPh[0] += _mInc[0];
                s = Math.Sin(tau * _phA) * _aA + Math.Sin(tau * _phB) * _aB + Math.Sin(tau * _mPh[0]) * _nA + _cA;
                _aA *= _kA; _aB *= _kB; _nA *= _nK; _cA *= _cK;
                break;
            }
            case 16:
            {
                double tr = Math.Sin(tau * _fB * _t / _sr);
                _phA += _fA * (1 + _pAmt * tr) / _sr;
                double env = _t < _atk ? (double)_t / _atk : _t < _atk + _gap ? 1 : _aA;
                if (_t >= _atk + _gap) _aA *= _kA;
                s = (Math.Sin(tau * _phA) * (0.8 + 0.2 * tr) + _f1.Run(Noise()) * _nA * 4) * env;
                break;
            }
            case 17:
            {
                double env = _t < _atk ? (double)_t / _atk : _t < _atk + _gap ? 1 : _aA;
                if (_t >= _atk + _gap) _aA *= _kA;
                double ph = _fA * _t / _sr;
                ph -= Math.Floor(ph);
                double rat = (1 - ph) * (1 - ph);
                s = _f1.Run(Noise()) * rat * env;
                break;
            }
            case 18:
            {
                _phA += _fA * (1 + _pAmt * (1 - _pe)) / _sr;
                _pe *= _pK;
                double x = Math.Sin(tau * _phA) + 0.4 * Math.Sin(2 * tau * _phA);
                s = Math.Tanh(1.5 * x) * 0.8 * (_t < _atk ? (double)_t / _atk : 1) * _aA;
                _aA *= _kA;
                break;
            }
            case 19:
            {
                _phA += _fA * (0.6 + 0.4 * _aA) / _sr;
                double ph = _phA - Math.Floor(_phA), rat = (1 - ph) * (1 - ph) * (1 - ph);
                s = _f1.Run(Noise()) * rat * _aA;
                _aA *= _kA;
                break;
            }
            default:
            {
                double env = _t < _atk ? (double)_t / _atk : _aA;
                if (_t >= _atk) _aA *= _kA;
                s = _f1.Run(Noise()) * env;
                break;
            }
        }
        _t++;
        if (_drive > 0) s = Math.Tanh(s * _drive) * _driveNorm;
        _vol += (_volT - _vol) * 0.01;
        if (_choking) _choke *= _chokeK;
        return (float)(s * _gain * _vol * _choke);
    }
}
