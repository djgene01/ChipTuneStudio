namespace ChipTuneStudio.Core;

/// <summary>Per-frame (60 Hz) parameters computed by the sound driver and handed to the chip voice.</summary>
public struct FrameParams
{
    public double Freq;    // Hz, after arpeggio / vibrato / slide
    public double Semis;   // same pitch as a fractional MIDI note
    public double Volume;  // 0..1
    public int Duty;
    // synth features (studio console; all zero / false on the classic driver path)
    public double CutoffOffset; // semitones added to the instrument filter cutoff (track automation)
    public double Resonance;    // filter resonance override 0..1, valid when HasResonance
    public bool HasResonance;
}

/// <summary>Per-note context of the studio console's synth features.</summary>
/// <param name="Velocity">Key velocity 0..127.</param>
/// <param name="Pan">Note pan offset -1..1.</param>
/// <param name="SmoothPitch">Glide between the 60 Hz pitch updates (portamento / pitch-bend automation).</param>
public readonly record struct VoiceContext(int Velocity, double Pan, bool SmoothPitch);

public interface IVoice
{
    /// <summary>True if the voice runs its own amplitude envelope (FM); the driver then sends a flat volume.</summary>
    bool OwnEnvelope { get; }
    void NoteOn(Instrument inst, int pitch);
    void NoteOff();
    void Frame(Instrument inst, FrameParams p);
    float Next();
}

/// <summary>A voice made for polyphonic channels: NoteOn always restarts from silence, and it reports when it has rung out.</summary>
public interface IPolyVoice : IVoice
{
    bool Silent { get; }
}

/// <summary>Linear feedback shift register, configurable to match the various chips' noise generators.</summary>
public sealed class Lfsr
{
    readonly int _bits, _tapA, _tapB, _extra;
    uint _s;

    public Lfsr(int bits, int tapA, int tapB, int extra = -1, uint seed = 1)
    {
        _bits = bits; _tapA = tapA; _tapB = tapB; _extra = extra; _s = seed;
    }

    public float Clock()
    {
        uint fb = (_s >> _tapA) & 1;
        if (_tapB >= 0) fb ^= (_s >> _tapB) & 1;
        _s >>= 1;
        _s |= fb << (_bits - 1);
        if (_extra >= 0) _s = (_s & ~(1u << _extra)) | (fb << _extra);
        return (_s & 1) != 0 ? 1f : 0f;
    }
}

public delegate void StepConfig(StepVoice v, Instrument inst, FrameParams p);

/// <summary>
/// Generic "stepped" generator: a level table (pulse duty, triangle staircase, wavetable) or an LFSR
/// clocked at StepRate steps/second. Each output sample is the exact average of the stepped signal
/// over the sample interval, which keeps the hard digital edges without gross aliasing.
/// </summary>
public sealed class StepVoice : IVoice
{
    readonly double _sr;
    readonly StepConfig _cfg;
    float[]? _table;
    double _mean = 0.5;
    int _index;
    double _frac;
    float _level;

    public double StepRate;
    public double Gain;
    public Lfsr? Noise;

    public StepVoice(double sampleRate, StepConfig cfg) { _sr = sampleRate; _cfg = cfg; }

    public bool OwnEnvelope => false;

    public void SetTable(float[] t)
    {
        if (ReferenceEquals(t, _table) && Noise == null) return;
        _table = t; Noise = null;
        double m = 0;
        foreach (var x in t) m += x;
        _mean = m / t.Length;
        _index %= t.Length;
        _level = t[_index];
    }

    public void SetNoise(Lfsr n)
    {
        if (ReferenceEquals(Noise, n)) return;
        Noise = n; _table = null; _mean = 0.5;
    }

    public void NoteOn(Instrument inst, int pitch) { }
    public void NoteOff() { }
    public void Frame(Instrument inst, FrameParams p) => _cfg(this, inst, p);

    public float Next()
    {
        double inc = StepRate / _sr;
        if (inc <= 0 || (Noise == null && _table == null)) return 0f;
        double rem = inc, acc = 0;
        while (rem > 0)
        {
            double avail = 1 - _frac;
            if (rem < avail) { acc += _level * rem; _frac += rem; break; }
            acc += _level * avail;
            rem -= avail;
            _frac = 0;
            if (Noise != null) _level = Noise.Clock();
            else { _index++; if (_index >= _table!.Length) _index = 0; _level = _table[_index]; }
        }
        return (float)((acc / inc - _mean) * 2 * Gain);
    }
}

/// <summary>AY-3-8910 channel: tone, noise or both mixed.</summary>
public sealed class AyVoice : IVoice
{
    readonly StepVoice _tone, _noise;
    int _mode;

    public AyVoice(StepVoice tone, StepVoice noise) { _tone = tone; _noise = noise; }
    public bool OwnEnvelope => false;
    public void NoteOn(Instrument inst, int pitch) { }
    public void NoteOff() { }

    public void Frame(Instrument inst, FrameParams p)
    {
        _mode = inst.Wave switch { "noise" => 1, "tone+noise" or "both" => 2, _ => 0 };
        _tone.Frame(inst, p);
        _noise.Frame(inst, p);
    }

    public float Next() => _mode switch
    {
        0 => _tone.Next(),
        1 => _noise.Next(),
        _ => (_tone.Next() + _noise.Next()) * 0.6f,
    };
}

/// <summary>MOS 6581 SID voice: 24-bit phase accumulator with triangle / saw / pulse / noise.</summary>
public sealed class SidVoice : IVoice
{
    const double Clock = 985248; // PAL C64
    const int Os = 4;
    static readonly int[] NoiseBits = { 20, 18, 14, 11, 9, 5, 2, 0 };

    readonly double _sr;
    double _phase, _inc, _vol, _target, _pw = 0.5;
    int _wave, _frames, _lastSeg;
    uint _lfsr = 0x7FFFF8;
    double _noise;

    public SidVoice(double sampleRate) { _sr = sampleRate; }
    public bool OwnEnvelope => false;
    public void NoteOn(Instrument inst, int pitch) { _frames = 0; }
    public void NoteOff() { }

    public void Frame(Instrument inst, FrameParams p)
    {
        double reg = Math.Clamp(Math.Round(p.Freq * 16777216.0 / Clock), 1, 65535);
        _inc = reg * Clock / 16777216.0 / (_sr * Os);
        _wave = inst.Wave switch { "triangle" => 0, "saw" => 1, "noise" => 3, _ => 2 };
        double pw = inst.PulseWidth <= 0 ? 50 : inst.PulseWidth;
        if (inst.PwmDepth > 0)
        {
            double ph = (_frames / 60.0 * inst.PwmRate) % 1.0;
            pw += inst.PwmDepth * (4 * Math.Abs(ph - 0.5) - 1);
        }
        _pw = Math.Clamp(pw, 3, 97) / 100.0;
        _target = p.Volume;
        _frames++;
    }

    public float Next()
    {
        double acc = 0;
        for (int i = 0; i < Os; i++)
        {
            _phase += _inc;
            if (_phase >= 1) _phase -= 1;
            switch (_wave)
            {
                case 0: acc += 4 * Math.Abs(_phase - 0.5) - 1; break;
                case 1: acc += 2 * _phase - 1; break;
                case 2: acc += _phase < _pw ? 1 : -1; break;
                default:
                    int seg = (int)(_phase * 16);
                    if (seg != _lastSeg)
                    {
                        _lastSeg = seg;
                        uint bit = ((_lfsr >> 22) ^ (_lfsr >> 17)) & 1;
                        _lfsr = ((_lfsr << 1) | bit) & 0x7FFFFF;
                        int v = 0;
                        foreach (int b in NoiseBits) v = (v << 1) | (int)((_lfsr >> b) & 1);
                        _noise = v / 127.5 - 1;
                    }
                    acc += _noise;
                    break;
            }
        }
        _vol += (_target - _vol) * 0.02;
        return (float)(acc / Os * _vol);
    }
}

/// <summary>Four-operator FM voice modelled on the Yamaha YM2612 (algorithms 0-7, op1 feedback).</summary>
public sealed class FmVoice : IVoice
{
    const double ModIndex = 4.0; // full-scale modulator = +/-4 cycles of phase, as on OPN chips
    public static readonly FmPatch DefaultPatch = new()
    {
        Algorithm = 4, Feedback = 3,
        Operators =
        {
            new FmOperator { Level = 30 }, new FmOperator(),
            new FmOperator { Level = 127 }, new FmOperator { Level = 127 },
        }
    };

    readonly double _sr;
    readonly double[] _phase = new double[4], _env = new double[4], _inc = new double[4], _tl = new double[4];
    readonly double[] _atk = new double[4], _dec = new double[4], _sus = new double[4], _rel = new double[4];
    readonly double[] _mul = new double[4];
    readonly int[] _stage = { 3, 3, 3, 3 };
    double _fb1, _fb2, _fbAmt, _vol, _target;
    int _alg;
    // YM2151 noise generator (x68000 channel FM 8): operator 4 outputs noise
    readonly bool _noiseCapable;
    bool _noise;
    uint _lfsr = 0x1234567;
    int _noiseSeg = -1;
    double _noiseVal;

    public FmVoice(double sampleRate) { _sr = sampleRate; }
    public FmVoice(double sampleRate, bool noiseCapable) { _sr = sampleRate; _noiseCapable = noiseCapable; }
    public bool OwnEnvelope => true;

    /// <summary>True once every operator has finished its release (or has decayed to nothing).</summary>
    public bool IsSilent
    {
        get
        {
            for (int i = 0; i < 4; i++)
                if (_stage[i] == 0 || (_stage[i] != 3 && _tl[i] > 0 && _env[i] >= 1e-4)) return false;
            return true;
        }
    }

    public void NoteOn(Instrument inst, int pitch)
    {
        var patch = inst.Fm is { Operators.Count: > 0 } ? inst.Fm : DefaultPatch;
        _alg = Math.Clamp(patch.Algorithm, 0, 7);
        int fb = Math.Clamp(patch.Feedback, 0, 7);
        _fbAmt = fb == 0 ? 0 : Math.Pow(2, fb - 7);
        for (int i = 0; i < 4; i++)
        {
            var op = i < patch.Operators.Count && patch.Operators[i] is { } given ? given : new FmOperator { Level = 127 };
            _tl[i] = op.Level >= 127 ? 0 : Math.Pow(10, -0.75 * op.Level / 20.0);
            _atk[i] = op.AttackMs <= 0 ? 1 : 1.0 / (op.AttackMs / 1000.0 * _sr);
            _dec[i] = Math.Exp(-1.0 / (Math.Max(1, op.DecayMs) / 1000.0 / 3.0 * _sr));
            _rel[i] = Math.Exp(-1.0 / (Math.Max(1, op.ReleaseMs) / 1000.0 / 4.0 * _sr));
            _sus[i] = double.IsFinite(op.Sustain) ? Math.Clamp(op.Sustain, 0, 1) : 1;
            // (the guards only catch non-finite / absurd values; normal patches compute exactly as before)
            double mult = double.IsFinite(op.Multiple) ? Math.Min(op.Multiple, 64) : 1;
            double detune = double.IsFinite(op.DetuneCents) ? Math.Clamp(op.DetuneCents, -4800, 4800) : 0;
            _mul[i] = (mult <= 0 ? 0.5 : mult) * Math.Pow(2, detune / 1200.0);
            _stage[i] = 0;
            _phase[i] = 0;
        }
        _fb1 = _fb2 = 0;
        _noise = _noiseCapable && patch.Noise;
    }

    public void NoteOff()
    {
        for (int i = 0; i < 4; i++) if (_stage[i] < 2) _stage[i] = 2;
    }

    public void Frame(Instrument inst, FrameParams p)
    {
        for (int i = 0; i < 4; i++) _inc[i] = p.Freq * _mul[i] / _sr;
        _target = p.Volume;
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
        _phase[i] += _inc[i];
        if (_phase[i] >= 1) _phase[i] -= Math.Floor(_phase[i]);
        if (_noise && i == 3)
        {
            int seg = (int)(_phase[i] * 8);
            if (seg != _noiseSeg)
            {
                _noiseSeg = seg;
                _lfsr ^= _lfsr << 13; _lfsr ^= _lfsr >> 17; _lfsr ^= _lfsr << 5;
                _noiseVal = (int)_lfsr / 2147483648.0;
            }
            return _noiseVal * _env[i] * _tl[i];
        }
        return Math.Sin(2 * Math.PI * (_phase[i] + mod)) * _env[i] * _tl[i];
    }

    public float Next()
    {
        const double M = ModIndex;
        double o1 = Op(0, (_fb1 + _fb2) * _fbAmt);
        _fb2 = _fb1; _fb1 = o1;
        double o2, o3, o4, outp;
        switch (_alg)
        {
            case 0: o2 = Op(1, o1 * M); o3 = Op(2, o2 * M); o4 = Op(3, o3 * M); outp = o4; break;
            case 1: o2 = Op(1, 0); o3 = Op(2, (o1 + o2) * M); o4 = Op(3, o3 * M); outp = o4; break;
            case 2: o2 = Op(1, 0); o3 = Op(2, o2 * M); o4 = Op(3, (o1 + o3) * M); outp = o4; break;
            case 3: o2 = Op(1, o1 * M); o3 = Op(2, 0); o4 = Op(3, (o2 + o3) * M); outp = o4; break;
            case 4: o2 = Op(1, o1 * M); o3 = Op(2, 0); o4 = Op(3, o3 * M); outp = o2 + o4; break;
            case 5: o2 = Op(1, o1 * M); o3 = Op(2, o1 * M); o4 = Op(3, o1 * M); outp = o2 + o3 + o4; break;
            case 6: o2 = Op(1, o1 * M); o3 = Op(2, 0); o4 = Op(3, 0); outp = o2 + o3 + o4; break;
            default: o2 = Op(1, 0); o3 = Op(2, 0); o4 = Op(3, 0); outp = o1 + o2 + o3 + o4; break;
        }
        _vol += (_target - _vol) * 0.02;
        return (float)(outp * 0.7 * _vol);
    }
}

/// <summary>Sample playback voice: SNES S-DSP (4-tap smoothing interpolation), Amiga Paula (8-bit, no
/// interpolation, period-quantised) or NES DPCM (1-bit delta, 16 fixed rates, no volume control).</summary>
public sealed class SampleVoice : IVoice
{
    public enum Mode { Snes, Amiga, Dpcm, Adpcm }

    static readonly double[] DpcmRates =
    {
        4182, 4710, 5264, 5593, 6258, 7046, 7919, 8363, 9420, 11186, 12604, 13983, 16885, 21307, 24858, 33144
    };

    readonly double _sr;
    readonly Mode _mode;
    Sample? _smp;
    static readonly double[] AdpcmRates = { 3906.25, 5208.33, 7812.5, 10416.67, 15625 };
    double _pos, _rate, _vol, _target, _hold = 1;
    bool _playing;

    public SampleVoice(double sampleRate, Mode mode) { _sr = sampleRate; _mode = mode; }
    public bool OwnEnvelope => false;

    public void NoteOn(Instrument inst, int pitch)
    {
        string name = inst.Wave ?? (_mode == Mode.Dpcm ? "kick" : "square");
        _smp = _mode == Mode.Dpcm ? SampleBank.GetDpcm(name) : SampleBank.Get(name);
        if (inst.Sample is { } user && (_mode == Mode.Dpcm ? user.GetDpcmSample() : user.GetSample()) is { } us) _smp = us;
        _pos = 0;
        _playing = true;
        if (_mode == Mode.Dpcm || _mode == Mode.Adpcm) _vol = 1;
    }

    public void NoteOff() { }

    public void Frame(Instrument inst, FrameParams p)
    {
        if (_smp == null) return;
        switch (_mode)
        {
            case Mode.Snes:
            {
                double ratio = _smp.Rate * p.Freq / _smp.BaseFreq / 32000.0;
                ratio = Math.Clamp(Math.Round(ratio * 4096) / 4096, 1 / 4096.0, 16383 / 4096.0); // 14-bit pitch register
                _rate = ratio * 32000.0;
                _target = Math.Round(p.Volume * 127) / 127;
                break;
            }
            case Mode.Amiga:
            {
                double r = _smp.Rate * p.Freq / _smp.BaseFreq;
                int decim = 1;
                while (r > 28600) { r /= 2; decim *= 2; } // Paula tops out ~28.6 kHz: use an octave-up resample
                double period = Math.Clamp(Math.Round(3546895.0 / r), 124, 65535);
                _rate = 3546895.0 / period * decim;
                _target = Math.Round(p.Volume * 64) / 64;
                break;
            }
            case Mode.Adpcm:
            {
                // MSM6258-style: five fixed playback rates and no volume register (C4 and up = 15.6 kHz = natural speed)
                int idx = Math.Clamp(4 - (int)Math.Ceiling((60 - p.Semis) / 5.0), 0, 4);
                _rate = _smp.Rate * AdpcmRates[idx] / 15625.0;
                _hold = _smp.Rate / 15625.0;
                _target = p.Volume > 0.01 ? 1 : 0;
                break;
            }
            default:
            {
                int idx = Math.Clamp(15 - (60 - (int)Math.Round(p.Semis)), 0, 15);
                _rate = DpcmRates[idx];
                _target = p.Volume > 0.01 ? 1 : 0;
                break;
            }
        }
    }

    float Get(int i)
    {
        var d = _smp!.Data;
        if (i < 0) return d[0];
        if (i >= d.Length)
        {
            if (_smp.LoopStart < 0) return 0;
            int ll = d.Length - _smp.LoopStart;
            i = _smp.LoopStart + (i - _smp.LoopStart) % ll;
        }
        return d[i];
    }

    public float Next()
    {
        if (!_playing || _smp == null) return 0f;
        int i = (int)_pos;
        double s;
        if (_mode == Mode.Snes)
        {
            double t = _pos - i, t2 = t * t, t3 = t2 * t;
            // cubic B-spline kernel: all-positive and slightly low-passing, like the S-DSP gaussian table
            s = Get(i - 1) * ((1 - t) * (1 - t) * (1 - t) / 6)
              + Get(i) * ((3 * t3 - 6 * t2 + 4) / 6)
              + Get(i + 1) * ((-3 * t3 + 3 * t2 + 3 * t + 1) / 6)
              + Get(i + 2) * (t3 / 6);
        }
        else if (_mode == Mode.Amiga) s = Math.Round(Get(i) * 127) / 127;
        else if (_mode == Mode.Adpcm) s = Math.Round(Get((int)(Math.Floor(_pos / _hold) * _hold)) * 2047) / 2047; // 15.6 kHz hold, 12-bit
        else s = Get(i);

        _pos += _rate / _sr;
        int len = _smp.Data.Length;
        if (_pos >= len)
        {
            if (_smp.LoopStart >= 0)
            {
                int ll = len - _smp.LoopStart;
                _pos = _smp.LoopStart + (_pos - _smp.LoopStart) % ll;
            }
            else _playing = false;
        }
        _vol += (_target - _vol) * (_mode == Mode.Dpcm ? 1.0 : _mode == Mode.Adpcm ? 0.2 : 0.02);
        return (float)(s * _vol);
    }
}
