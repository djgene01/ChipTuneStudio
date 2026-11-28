namespace ChipTuneStudio.Core;

/// <summary>
/// FM voice in the style of the Yamaha OPL chips: YM3812 (OPL2, 2 operators, waveforms 0..3) and YMF262 (OPL3,
/// waveforms 0..7, optional 4-operator channels). Uses the same FmPatch model as the YM2612 voice: operator
/// multiple / level / envelope times, feedback on operator 1, plus the OPL extras operator.wave, operator.tremolo,
/// operator.vibrato and patch.noise. An emulation of how the chips work, not a cycle-exact one: envelopes are set
/// in milliseconds, there is no key scaling and no separate rhythm mode (patch.noise stands in for it).
/// </summary>
public sealed class OplVoice : IVoice
{
    const double ModIndex = 4.0;       // full-scale modulator = +/-4 cycles of phase
    const double TremoloHz = 3.7, VibratoHz = 6.1;
    const double TremoloDepth = 0.109; // 1 dB
    const double VibratoDepth = 0.00405; // 7 cents

    public static readonly FmPatch DefaultPatch = new()
    {
        Algorithm = 0, Feedback = 4,
        Operators = { new FmOperator { Level = 24, DecayMs = 600, Sustain = 0.8 }, new FmOperator { Level = 4 } },
    };

    readonly double _sr;
    readonly bool _fourOp;
    readonly int _waveMask;
    readonly double[] _phase = new double[4], _env = new double[4], _inc = new double[4], _tl = new double[4];
    readonly double[] _atk = new double[4], _dec = new double[4], _sus = new double[4], _rel = new double[4], _mul = new double[4];
    readonly int[] _stage = { 3, 3, 3, 3 }, _wave = new int[4];
    readonly bool[] _trem = new bool[4], _vib = new bool[4];
    int _ops = 2, _alg, _noiseSeg = -1;
    bool _noise, _lfoUsed;
    uint _lfsr = 0x2468ACE1;
    double _fb1, _fb2, _fbAmt, _vol, _target, _lfoT, _lfoV, _tremAmp = 1, _vibMul = 1, _noiseVal;

    /// <param name="fourOpCapable">Channel may play 4-operator patches (OPL3 channels 1..6).</param>
    /// <param name="waveMask">3 = OPL2 (waveforms 0..3), 7 = OPL3 (0..7).</param>
    public OplVoice(double sampleRate, bool fourOpCapable, int waveMask)
    {
        _sr = sampleRate; _fourOp = fourOpCapable; _waveMask = waveMask;
    }

    public bool OwnEnvelope => true;

    public void NoteOn(Instrument inst, int pitch)
    {
        var patch = inst.Fm is { Operators.Count: > 0 } ? inst.Fm : DefaultPatch;
        // a 4-operator patch on a 2-operator channel plays as its first two operators
        _ops = _fourOp && patch.Operators.Count >= 4 ? 4 : 2;
        _alg = _ops == 4 ? Math.Clamp(patch.Algorithm, 0, 3) : patch.Algorithm & 1;
        int fb = Math.Clamp(patch.Feedback, 0, 7);
        _fbAmt = fb == 0 ? 0 : Math.Pow(2, fb - 7);
        _noise = patch.Noise;
        _lfoUsed = false;
        for (int i = 0; i < 4; i++)
        {
            var op = i < _ops && i < patch.Operators.Count && patch.Operators[i] is { } o ? o : new FmOperator { Level = 127 };
            _tl[i] = op.Level >= 127 ? 0 : Math.Pow(10, -0.75 * Math.Max(0, op.Level) / 20.0);
            _atk[i] = op.AttackMs <= 0 ? 1 : 1.0 / (op.AttackMs / 1000.0 * _sr);
            _dec[i] = Math.Exp(-1.0 / (Math.Max(1, op.DecayMs) / 1000.0 / 3.0 * _sr));
            _rel[i] = Math.Exp(-1.0 / (Math.Max(1, op.ReleaseMs) / 1000.0 / 4.0 * _sr));
            _sus[i] = double.IsFinite(op.Sustain) ? Math.Clamp(op.Sustain, 0, 1) : 1;
            double mul = double.IsFinite(op.Multiple) && op.Multiple > 0 ? Math.Min(op.Multiple, 15) : 0.5;
            _mul[i] = mul * Math.Pow(2, (double.IsFinite(op.DetuneCents) ? Math.Clamp(op.DetuneCents, -1200, 1200) : 0) / 1200.0);
            _wave[i] = Math.Clamp(op.Wave, 0, 7) & _waveMask;
            _trem[i] = op.Tremolo; _vib[i] = op.Vibrato;
            if (i < _ops && (op.Tremolo || op.Vibrato)) _lfoUsed = true;
            _stage[i] = i < _ops ? 0 : 3;
            _phase[i] = 0;
        }
        _fb1 = _fb2 = 0;
        _lfoT = 0; _tremAmp = 1; _vibMul = 1;
    }

    public void NoteOff()
    {
        for (int i = 0; i < 4; i++) if (_stage[i] < 2) _stage[i] = 2;
    }

    public void Frame(Instrument inst, FrameParams p)
    {
        for (int i = 0; i < 4; i++) _inc[i] = Math.Min(p.Freq * _mul[i] / _sr, 0.49);
        _target = p.Volume;
    }

    static double Shape(int w, double x)
    {
        switch (w)
        {
            case 0: return Math.Sin(2 * Math.PI * x);
            case 1: return x < 0.5 ? Math.Sin(2 * Math.PI * x) : 0;
            case 2: return Math.Abs(Math.Sin(2 * Math.PI * x));
            case 3: return (x < 0.5 ? x : x - 0.5) < 0.25 ? Math.Abs(Math.Sin(2 * Math.PI * x)) : 0;
            case 4: return x < 0.5 ? Math.Sin(4 * Math.PI * x) : 0;
            case 5: return x < 0.5 ? Math.Abs(Math.Sin(4 * Math.PI * x)) : 0;
            case 6: return x < 0.5 ? 1 : -1;
            default: return x < 0.5 ? Math.Pow(2, -16 * x) : -Math.Pow(2, -16 * (1 - x));
        }
    }

    double Op(int i, double mod)
    {
        switch (_stage[i])
        {
            case 0:
                _env[i] += _atk[i];
                if (_env[i] >= 1) { _env[i] = 1; _stage[i] = 1; }
                break;
            case 1: _env[i] = _sus[i] + (_env[i] - _sus[i]) * _dec[i]; break;
            case 2:
                _env[i] *= _rel[i];
                if (_env[i] < 1e-5) { _env[i] = 0; _stage[i] = 3; }
                break;
            default: return 0;
        }
        _phase[i] += _vib[i] ? _inc[i] * _vibMul : _inc[i];
        if (_phase[i] >= 1) _phase[i] -= Math.Floor(_phase[i]);
        double amp = _env[i] * _tl[i];
        if (_trem[i]) amp *= _tremAmp;
        if (_noise && i == _ops - 1)
        {
            int seg = (int)(_phase[i] * 8);
            if (seg != _noiseSeg)
            {
                _noiseSeg = seg;
                _lfsr ^= _lfsr << 13; _lfsr ^= _lfsr >> 17; _lfsr ^= _lfsr << 5;
                _noiseVal = (int)_lfsr / 2147483648.0;
            }
            return _noiseVal * amp;
        }
        double x = _phase[i] + mod;
        x -= Math.Floor(x);
        return Shape(_wave[i], x) * amp;
    }

    public float Next()
    {
        const double M = ModIndex;
        if (_lfoUsed)
        {
            _lfoT += 1 / _sr;
            double t = _lfoT * TremoloHz;
            t -= Math.Floor(t);
            _tremAmp = 1 - TremoloDepth * (1 - Math.Abs(2 * t - 1));   // dips by up to 1 dB
            _lfoV = _lfoT * VibratoHz;
            _lfoV -= Math.Floor(_lfoV);
            _vibMul = 1 + VibratoDepth * (4 * Math.Abs(_lfoV - 0.5) - 1);
        }
        double o1 = Op(0, (_fb1 + _fb2) * _fbAmt);
        _fb2 = _fb1; _fb1 = o1;
        double outp;
        if (_ops == 2) outp = _alg == 0 ? Op(1, o1 * M) : o1 + Op(1, 0);
        else
        {
            double o2, o3, o4;
            switch (_alg)
            {
                case 0: o2 = Op(1, o1 * M); o3 = Op(2, o2 * M); o4 = Op(3, o3 * M); outp = o4; break;
                case 1: o2 = Op(1, 0); o3 = Op(2, o2 * M); o4 = Op(3, o3 * M); outp = o1 + o4; break;
                case 2: o2 = Op(1, o1 * M); o3 = Op(2, 0); o4 = Op(3, o3 * M); outp = o2 + o4; break;
                default: o2 = Op(1, 0); o3 = Op(2, o2 * M); o4 = Op(3, 0); outp = o1 + o3 + o4; break;
            }
        }
        _vol += (_target - _vol) * 0.02;
        return (float)(outp * 0.7 * _vol);
    }
}
