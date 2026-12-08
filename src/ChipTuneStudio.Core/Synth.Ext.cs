using static ChipTuneStudio.Core.SynthFeatures;

namespace ChipTuneStudio.Core;

// Synth features of the studio voice: DX7-style FM, unison / supersaw / sub-oscillator, the per-voice filter,
// stereo output and pitch smoothing. This path is only entered through NoteOn(inst, pitch, ctx); the classic
// NoteOn / Frame / Next path in Synth.cs is untouched, so projects without synth features render as before.
public sealed partial class SynthVoice
{
    const int FilterCtl = 32; // filter control interval in samples (envelope, LFO, coefficient ramp)
    static readonly double[] SuperSpread = { -1, -0.571, -0.177, 0, 0.181, 0.565, 0.979 };

    bool _x, _stereo, _smooth;
    DxVoice? _dx;
    DrumVoice? _drum;
    AnalogBank? _ana;
    int _velocity;
    double _panL = 1, _panR = 1, _incTarget, _noteSemis, _cutAuto, _resAuto = double.NaN;

    // unison oscillator bank + sub oscillator
    readonly double[] _uPh = new double[7], _uRatio = new double[7], _uL = new double[7], _uR = new double[7];
    int _uN, _uWave;
    double _uGain, _subPh, _subLevel;

    // filter
    bool _fOn, _fFirst;
    int _fType, _fCnt, _fStage;
    double _fG, _fGStep, _fK, _fComp, _fEnv, _fAtk, _fDecK, _fSus, _fRelK, _fBase, _fEnvAmt, _fKey, _fLfoPh, _fLfoInc,
        _fLfoDepth, _fVel, _fDrive, _fDriveNorm, _fRes, _cutSm;
    double _l1, _l2, _l3, _l4, _r1, _r2, _r3, _r4;

    /// <summary>True if the last note produced a stereo signal (unison spread or note pan).</summary>
    public bool IsStereo => _x && _stereo;

    /// <summary>True if the instrument needs the synth-feature path of the studio voice.</summary>
    public static bool UsesSynthFeatures(Instrument i) =>
        i.Filter != null || i.Distortion != null || i.Dx != null || i.Analog != null || i.Drum != null || i.Unison != null || i.SubLevel != 0 || i.GlideMs != 0 ||
        string.Equals(i.Wave, "supersaw", StringComparison.OrdinalIgnoreCase);

    /// <summary>Note start with the synth features enabled (filter, unison, DX, velocity, pan).</summary>
    public void NoteOn(Instrument inst, int pitch, in VoiceContext ctx)
    {
        NoteOn(inst, pitch); // generator selection of the classic path (also clears _x)
        _x = true;
        _velocity = Math.Clamp(ctx.Velocity, 0, 127);
        double pan = C(ctx.Pan, -1, 1, 0);
        _panL = Math.Min(1, 1 - pan); _panR = Math.Min(1, 1 + pan);
        _stereo = pan != 0;
        _smooth = ctx.SmoothPitch;
        _cutAuto = 0; _resAuto = double.NaN; _noteSemis = pitch; _incTarget = 0;
        _uN = 0; _subLevel = 0;
        ChokeGroup = inst.Dx == null && inst.Drum is { } dp ? Math.Clamp(dp.ChokeGroup, 0, 16) : 0;

        if (inst.Dx is { Operators: not null } dx)
        {
            _gen = Gen.Dx; _fm = null; _step = null; _smp = null;
            (_dx ??= new DxVoice(_sr)).NoteOn(dx, pitch, _velocity);
        }
        else if (inst.Drum is { } drum)
        {
            _gen = Gen.Drum; _fm = null; _step = null; _smp = null;
            (_drum ??= new DrumVoice(_sr)).NoteOn(drum, pitch - (inst.DefaultNote ?? 60));
        }
        else if (inst.Analog is { Oscillators.Count: > 0 } ana)
        {
            _gen = Gen.Analog; _fm = null; _step = null; _smp = null;
            (_ana ??= new AnalogBank(_sr)).NoteOn(ana, inst.Unison, pitch);
            if (_ana.Stereo) _stereo = true;
        }
        else if (_gen is Gen.Pulse or Gen.Saw or Gen.Triangle or Gen.Sine)
        {
            bool super = string.Equals(inst.Wave, "supersaw", StringComparison.OrdinalIgnoreCase);
            var u = inst.Unison;
            int n = u != null ? Math.Clamp(u.Voices, 1, 7) : super ? 7 : 1;
            double sub = C(inst.SubLevel, 0, 1);
            if (super || n > 1 || sub > 0)
            {
                _uWave = super || _gen == Gen.Saw ? 0 : _gen == Gen.Pulse ? 1 : _gen == Gen.Triangle ? 2 : 3;
                _gen = Gen.Uni;
                double detune = C(u?.DetuneCents ?? (super ? 18 : 12), 0, 100, 12), spread = C(u?.Spread ?? (super ? 0.6 : 0.5), 0, 1, 0);
                for (int i = 0; i < n; i++)
                {
                    double d = n == 1 ? 0 : n == 7 && super ? SuperSpread[i] : 2.0 * i / (n - 1) - 1;
                    _uRatio[i] = Math.Pow(2, d * detune / 1200.0);
                    double p = d * spread;
                    _uL[i] = Math.Min(1, 1 - p); _uR[i] = Math.Min(1, 1 + p);
                    double ph = 0.137 + i * 0.6180339887;
                    _uPh[i] = n == 1 ? (_uWave == 2 ? 0.25 : 0) : ph - Math.Floor(ph);
                }
                _uN = n;
                _uGain = (_uWave < 2 ? 0.9 : 1.0) / Math.Sqrt(n);
                _subLevel = sub; _subPh = 0;
                if (n > 1 && spread > 0) _stereo = true;
            }
        }

        _fOn = false;
        if (inst.Filter is { } f)
        {
            _fOn = true; _fFirst = true; _fCnt = 0;
            _fType = (f.Type ?? "").ToLowerInvariant() switch { "highpass" => 1, "bandpass" => 2, "notch" => 3, "lowpass24" => 4, "ladder" => 5, _ => 0 };
            _fBase = 69 + 12 * Math.Log2(C(f.CutoffHz, 16, 19800, 2000) / 440.0);
            _fRes = C(f.Resonance, 0, 1, 0.2);
            _fEnvAmt = C(f.EnvAmount, -96, 96, 0);
            double tickMs = FilterCtl * 1000.0 / _sr;
            _fAtk = f.AttackMs <= 0 ? 0 : tickMs / f.AttackMs;
            _fDecK = Math.Exp(-tickMs * 3 / Math.Max(1, f.DecayMs));
            _fRelK = Math.Exp(-tickMs * 3 / Math.Max(1, f.ReleaseMs));
            _fSus = C(f.Sustain, 0, 1, 0);
            _fStage = f.AttackMs <= 0 ? 1 : 0;
            _fEnv = f.AttackMs <= 0 ? 1 : 0;
            _fKey = C(f.KeyTrack, 0, 1, 0);
            _fLfoInc = C(f.LfoRateHz, 0, 50, 0) * FilterCtl / _sr;
            _fLfoDepth = C(f.LfoDepth, 0, 48, 0);
            _fLfoPh = 0;
            _fVel = C(f.VelocityAmount, -96, 96, 0) * _velocity / 127.0;
            double drive = C(f.Drive, 0, 1, 0);
            _fDrive = drive > 0 ? 1 + 6 * drive : 0;
            _fDriveNorm = drive > 0 ? 1 / Math.Tanh(_fDrive) : 1;
            _l1 = _l2 = _l3 = _l4 = _r1 = _r2 = _r3 = _r4 = 0;
        }
        DistortionOn(inst.Distortion);
    }

    /// <summary>Choke group of the sounding note (0 = none).</summary>
    public int ChokeGroup { get; private set; }

    /// <summary>Cut a ringing drum-machine hit off within a few milliseconds.</summary>
    public void Choke() { if (_gen == Gen.Drum) _drum!.Choke(); }

    void NoteOffX()
    {
        if (_gen == Gen.Dx) _dx!.NoteOff();
        if (_fOn && _fStage < 2) _fStage = 2;
    }

    void FrameX(Instrument inst, FrameParams p)
    {
        _cutAuto = C(p.CutoffOffset, -96, 96, 0);
        _resAuto = p.HasResonance ? C(p.Resonance, 0, 1, 0) : double.NaN;
        _noteSemis = p.Semis;
        if (_gen == Gen.Dx) { _dx!.Frame(p.Freq, p.Volume, _smooth); _first = false; _frames++; return; }
        if (_gen == Gen.Fm) { _fm!.Frame(inst, p); _first = false; _frames++; return; }
        if (_gen == Gen.Drum) { _drum!.Frame(p.Volume); _first = false; _frames++; return; }

        double f = Math.Min(p.Freq, _sr * 0.45);
        _incTarget = f / _sr;
        if (_first || !_smooth) _inc = _incTarget;
        switch (_gen)
        {
            case Gen.Pulse:
            case Gen.Uni:
            {
                double pw = _fixedPw > 0 ? _fixedPw
                    : inst.PulseWidth > 0 ? inst.PulseWidth
                    : p.Duty switch { 0 => 12.5, 1 => 25, 3 => 75, _ => 50 };
                if (inst.PwmDepth > 0)
                {
                    double ph = (_frames / 60.0 * inst.PwmRate) % 1.0;
                    pw += inst.PwmDepth * (4 * Math.Abs(ph - 0.5) - 1);
                }
                _pwTarget = C(pw, 3, 97, 50) / 100.0;
                if (_first) _pw = _pwTarget;
                break;
            }
            case Gen.Analog:
            {
                double off = 0;
                if (inst.PwmDepth > 0)
                {
                    double ph = (_frames / 60.0 * inst.PwmRate) % 1.0;
                    off = inst.PwmDepth * (4 * Math.Abs(ph - 0.5) - 1) / 100.0;
                }
                _ana!.SetPwm(off, _first);
                break;
            }
            case Gen.Step:
                _step!.StepRate = _noise ? Math.Min(Music.Freq(p.Semis) * 32, _sr * 8) : f * _tableLen;
                break;
            case Gen.Sample:
                _rate = _smp!.Rate * p.Freq / _smp.BaseFreq / _sr;
                break;
        }

        _target = p.Volume;
        if (_first) _fast = true;
        else { _fast = false; _volStep = (_target - _vol) / _spf; _ramp = _spf; }
        _first = false;
        _frames++;
    }

    void FilterControl()
    {
        _fCnt = FilterCtl;
        switch (_fStage)
        {
            case 0:
                _fEnv += _fAtk;
                if (_fEnv >= 1) { _fEnv = 1; _fStage = 1; }
                break;
            case 1: _fEnv = _fSus + (_fEnv - _fSus) * _fDecK; break;
            default: _fEnv *= _fRelK; break;
        }
        double lfo = 0;
        if (_fLfoDepth != 0 && _fLfoInc > 0)
        {
            lfo = _fLfoDepth * Math.Sin(2 * Math.PI * _fLfoPh);
            _fLfoPh += _fLfoInc;
            if (_fLfoPh >= 1) _fLfoPh -= Math.Floor(_fLfoPh);
        }
        if (_fFirst) _cutSm = _cutAuto; else _cutSm += (_cutAuto - _cutSm) * 0.06;
        double semis = _fBase + _fEnvAmt * _fEnv + _fKey * (_noteSemis - 60) + lfo + _fVel + _cutSm;
        double fc = Math.Clamp(440.0 * Math.Pow(2, (Math.Clamp(semis, -60, 160) - 69) / 12.0), 16, _sr * 0.45);
        double g = Math.Tan(Math.PI * fc / _sr);
        double res = double.IsNaN(_resAuto) ? _fRes : _resAuto;
        // ladder: k is the feedback 0..3.92 (approaches but never reaches self-oscillation at 4)
        double k = _fType == 5 ? 3.95 * (1 - Math.Exp(-5 * res)) : 1 / (0.7071 * Math.Pow(28, res));
        double comp = _fType == 5 ? 1 + 0.5 * k : _fType is 2 or 3 ? 1 : 1 / (1 + 1.5 * res * res);
        if (_fFirst) { _fG = g; _fGStep = 0; _fK = k; _fComp = comp; _fFirst = false; }
        else { _fGStep = (g - _fG) / FilterCtl; _fK += (k - _fK) * 0.25; _fComp += (comp - _fComp) * 0.25; }
    }

    static double Svf(double v0, ref double ic1, ref double ic2, double g, double k, int type)
    {
        double a1 = 1 / (1 + g * (g + k)), a2 = g * a1, a3 = g * a2;
        double v3 = v0 - ic2;
        double v1 = a1 * ic1 + a2 * v3, v2 = ic2 + a2 * ic1 + a3 * v3;
        ic1 = 2 * v1 - ic1; ic2 = 2 * v2 - ic2;
        return type switch { 1 => v0 - k * v1 - v2, 2 => k * v1, 3 => v0 - k * v1, _ => v2 };
    }

    /// <summary>
    /// Moog-style 4-pole ladder: four zero-delay-feedback one-poles in a resonance loop solved without a unit delay,
    /// with the drive saturating the loop input (so resonance and drive interact like the analog circuit).
    /// Adapted from Walzer (MIT, (c) 2026 Dominik Scholz).
    /// </summary>
    static double Ladder(double x, ref double s1, ref double s2, ref double s3, ref double s4, double g, double k, double drive, double driveNorm)
    {
        double G = g / (1 + g), beta = 1 / (1 + g), G2 = G * G;
        double sigma = beta * (G2 * G * s1 + G2 * s2 + G * s3 + s4);
        double y4 = (G2 * G2 * x + sigma) / (1 + k * G2 * G2);
        double u = x - k * y4;
        if (drive > 0) u = Math.Tanh(u * drive) * driveNorm;
        double v = (u - s1) * G, y = v + s1; s1 = y + v; u = y;
        v = (u - s2) * G; y = v + s2; s2 = y + v; u = y;
        v = (u - s3) * G; y = v + s3; s3 = y + v; u = y;
        v = (u - s4) * G; y = v + s4; s4 = y + v;
        return y;
    }

    /// <summary>The generators of the classic path, before the amplitude envelope.</summary>
    double RawX()
    {
        double s;
        switch (_gen)
        {
            case Gen.Pulse:
            {
                _pw += (_pwTarget - _pw) * 0.004;
                double t = _phase, t2 = t - _pw;
                if (t2 < 0) t2 += 1;
                s = ((t < _pw ? 1 : -1) + Blep(t, _inc) - Blep(t2, _inc) - (2 * _pw - 1)) * 0.9;
                break;
            }
            case Gen.Saw: s = (2 * _phase - 1 - Blep(_phase, _inc)) * 0.9; break;
            case Gen.Triangle: s = 1 - 4 * Math.Abs(_phase - 0.5); break;
            case Gen.Sine: s = Math.Sin(2 * Math.PI * _phase); break;
            case Gen.Step: s = _step!.Next(); break;
            case Gen.Sample:
            {
                if (_smpDone) return 0;
                int i = (int)_pos;
                double t = _pos - i, a = Smp(i - 1), b = Smp(i), c = Smp(i + 1), d = Smp(i + 2);
                s = b + 0.5 * t * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));
                _pos += _rate;
                int len = _smp!.Data.Length;
                if (_pos >= len)
                {
                    if (_smp.LoopStart >= 0)
                    {
                        int ll = len - _smp.LoopStart;
                        _pos = _smp.LoopStart + (_pos - _smp.LoopStart) % ll;
                    }
                    else _smpDone = true;
                }
                break;
            }
            default: return 0;
        }
        _phase += _inc;
        if (_phase >= 1) _phase -= 1;
        return s;
    }

    void UniNext(out double l, out double r)
    {
        double inc0 = _inc, al = 0, ar = 0;
        if (_uWave == 1) _pw += (_pwTarget - _pw) * 0.004;
        bool st = _stereo && _uN > 1;
        for (int i = 0; i < _uN; i++)
        {
            double inc = Math.Min(inc0 * _uRatio[i], 0.45), ph = _uPh[i], v;
            switch (_uWave)
            {
                case 0: v = 2 * ph - 1 - Blep(ph, inc); break;
                case 1:
                {
                    double t2 = ph - _pw;
                    if (t2 < 0) t2 += 1;
                    v = (ph < _pw ? 1 : -1) + Blep(ph, inc) - Blep(t2, inc) - (2 * _pw - 1);
                    break;
                }
                case 2: v = 1 - 4 * Math.Abs(ph - 0.5); break;
                default: v = Math.Sin(2 * Math.PI * ph); break;
            }
            ph += inc;
            if (ph >= 1) ph -= 1;
            _uPh[i] = ph;
            if (st) { al += v * _uL[i]; ar += v * _uR[i]; }
            else al += v;
        }
        al *= _uGain;
        ar = st ? ar * _uGain : al;
        if (_subLevel > 0)
        {
            double inc = inc0 * 0.5, ph = _subPh, t2 = ph - 0.5;
            if (t2 < 0) t2 += 1;
            double v = ((ph < 0.5 ? 1 : -1) + Blep(ph, inc) - Blep(t2, inc)) * 0.9 * _subLevel;
            ph += inc;
            if (ph >= 1) ph -= 1;
            _subPh = ph;
            al += v; ar += v;
        }
        l = al; r = ar;
    }

    /// <summary>Next stereo sample of a note started with NoteOn(inst, pitch, ctx).</summary>
    public void NextStereo(out float l, out float r)
    {
        double sl, sr;
        bool own = false;
        switch (_gen)
        {
            case Gen.Dx: sl = sr = _dx!.Next(); own = true; break;
            case Gen.Fm: sl = sr = _fm!.Next(); own = true; break;
            case Gen.Drum: sl = sr = _drum!.Next(); own = true; break;
            case Gen.Analog:
                if (_smooth) _inc += (_incTarget - _inc) * 0.005;
                _ana!.Next(_inc, out sl, out sr);
                break;
            case Gen.Uni:
                if (_smooth) _inc += (_incTarget - _inc) * 0.005;
                UniNext(out sl, out sr);
                break;
            case Gen.None: l = r = 0; return;
            default:
                if (_smooth) _inc += (_incTarget - _inc) * 0.005;
                sl = sr = RawX();
                break;
        }

        if (_fOn)
        {
            if (--_fCnt <= 0) FilterControl();
            double g = _fG += _fGStep, k = _fK;
            bool two = _stereo && sl != sr;
            if (_fDrive > 0 && _fType != 5)
            {
                sl = Math.Tanh(sl * _fDrive) * _fDriveNorm;
                sr = two ? Math.Tanh(sr * _fDrive) * _fDriveNorm : sl;
            }
            if (_fType == 5)
            {
                sl = Ladder(sl, ref _l1, ref _l2, ref _l3, ref _l4, g, k, _fDrive, _fDriveNorm) * _fComp;
                sr = two ? Ladder(sr, ref _r1, ref _r2, ref _r3, ref _r4, g, k, _fDrive, _fDriveNorm) * _fComp : sl;
            }
            else if (_fType == 4)
            {
                sl = Svf(Svf(sl, ref _l1, ref _l2, g, k, 0), ref _l3, ref _l4, g, 1.4142, 0) * _fComp;
                sr = two ? Svf(Svf(sr, ref _r1, ref _r2, g, k, 0), ref _r3, ref _r4, g, 1.4142, 0) * _fComp : sl;
            }
            else
            {
                sl = Svf(sl, ref _l1, ref _l2, g, k, _fType) * _fComp;
                sr = two ? Svf(sr, ref _r1, ref _r2, g, k, _fType) * _fComp : sl;
            }
            if (!two) { _r1 = _l1; _r2 = _l2; _r3 = _l3; _r4 = _l4; }
        }

        if (_dOn) Distort(ref sl, ref sr, _stereo && sl != sr);

        if (!own)
        {
            if (_fast) _vol += (_target - _vol) * 0.03;
            else if (_ramp > 0) { _vol += _volStep; _ramp--; }
            sl *= _vol; sr *= _vol;
        }
        l = (float)(sl * _panL);
        r = (float)(sr * _panR);
    }
}
