namespace ChipTuneStudio.Core;

/// <summary>
/// Hybrid voice of the free-form "studio" console. On every NoteOn it picks a generator from the instrument,
/// so any instrument works on any track:
///   instrument.fm set            -> 4-operator FM (the YM2612 voice; operator envelopes, instrument ADSR ignored)
///   instrument.waveData set      -> stepped wavetable (any length up to 256; 4-bit, 5-bit or 8-bit values)
///   wave = square / pulse / null -> band-limited pulse (duty index 0..3 = 12.5/25/50/75 %, or pulseWidth percent, PWM)
///   wave = pulse25 / pulse12     -> fixed 25 % / 12.5 % pulse
///   wave = triangle / saw / sine -> band-limited oscillators
///   wave = noise                 -> LFSR noise, note pitch = brightness (noiseShort = metallic)
///   wave = a SampleBank name     -> sample playback (strings, piano, kick, snare, ...)
///   instrument.sample set        -> the embedded user sample (takes precedence over fm / waveData / wave)
/// Synth features (see Synth.Ext.cs; only used when the renderer drives the voice through NoteOn(inst, pitch, ctx)):
///   instrument.dx set            -> DX7-style 6-operator FM (takes precedence over everything else)
///   instrument.drum set          -> synthesised drum-machine hit (808 / 909 style, one-shot)
///   instrument.analog set        -> up to 3 oscillators with sync / ring / noise / pitch envelope
///   wave = supersaw / unison / subLevel -> stacked detuned oscillators with stereo spread and a sub-oscillator
///   instrument.filter            -> per-voice resonant filter with envelope, LFO, key tracking and drive
/// Volume is interpolated between the 60 Hz driver frames, so slow envelopes are smooth and chords stay clean.
/// </summary>
public sealed partial class SynthVoice : IPolyVoice
{
    enum Gen { None, Pulse, Saw, Triangle, Sine, Step, Fm, Sample, Dx, Uni, Analog, Drum }

    static readonly StepConfig NoConfig = (_, _, _) => { };
    static readonly HashSet<string> SampleNames = new(SampleBank.Names, StringComparer.OrdinalIgnoreCase);

    readonly double _sr;
    readonly int _spf;
    Gen _gen;
    FmVoice? _fm;
    StepVoice? _step;
    Sample? _smp;
    bool _noise, _first, _fast, _smpDone;
    int _tableLen, _ramp, _frames;
    double _phase, _inc, _pw = 0.5, _pwTarget = 0.5, _fixedPw, _vol, _target, _volStep, _pos, _rate;

    public SynthVoice(double sampleRate) { _sr = sampleRate; _spf = Math.Max(1, (int)(sampleRate / 60)); }

    public bool OwnEnvelope => _gen == Gen.Fm || _gen == Gen.Dx || _gen == Gen.Drum;

    public bool Silent => _gen switch
    {
        Gen.None => true,
        Gen.Fm => _fm!.IsSilent,
        Gen.Dx => _dx!.IsSilent,
        Gen.Drum => _drum!.IsSilent,
        Gen.Sample when _smpDone => true,
        _ => !_first && _target <= 0 && Math.Abs(_vol) < 1e-4,
    };

    /// <summary>True if the studio console would play this wave name as a sample.</summary>
    public static bool IsSampleWave(string? wave) => wave != null && Classify(wave) == Gen.Sample;

    static Gen Classify(string wave) => wave.ToLowerInvariant() switch
    {
        "square" or "pulse" or "pulse25" or "pulse12" => Gen.Pulse,
        "triangle" => Gen.Triangle,
        "saw" => Gen.Saw,
        "sine" => Gen.Sine,
        "noise" => Gen.Step,
        var w => SampleNames.Contains(w) ? Gen.Sample : Gen.Pulse,
    };

    public void NoteOn(Instrument inst, int pitch)
    {
        _fm = null; _step = null; _smp = null;
        _noise = false; _smpDone = false; _first = true; _fast = true; _x = false;
        _phase = 0; _pos = 0; _vol = 0; _target = 0; _ramp = 0; _frames = 0; _fixedPw = 0; _inc = 0; _rate = 0;

        if (inst.Sample?.GetSample() is { } user)
        {
            _gen = Gen.Sample;
            _smp = user;
            return;
        }
        if (inst.Fm is { Operators.Count: > 0 })
        {
            _gen = Gen.Fm;
            _fm = new FmVoice(_sr);
            _fm.NoteOn(inst, pitch);
            return;
        }
        if (inst.WaveData is { Length: > 1 } data)
        {
            int max = 0;
            foreach (int v in data) max = Math.Max(max, v);
            int levels = max <= 15 ? 15 : max <= 31 ? 31 : 255;
            _tableLen = Math.Min(data.Length, 256);
            _gen = Gen.Step;
            _step = new StepVoice(_sr, NoConfig) { Gain = 1 };
            _step.SetTable(Waves.FromData(data, _tableLen, levels));
            return;
        }

        string wave = (inst.Wave ?? "pulse").ToLowerInvariant();
        _gen = Classify(wave);
        switch (_gen)
        {
            case Gen.Pulse:
                _fixedPw = wave == "pulse25" ? 25 : wave == "pulse12" ? 12.5 : 0;
                break;
            case Gen.Triangle:
                _phase = 0.25; // start at the zero crossing
                break;
            case Gen.Step:
                _noise = true;
                _step = new StepVoice(_sr, NoConfig) { Gain = 0.8 };
                _step.SetNoise(inst.NoiseShort ? new Lfsr(15, 0, 6) : new Lfsr(15, 0, 1));
                break;
            case Gen.Sample:
                _smp = SampleBank.Get(wave);
                break;
        }
    }

    public void NoteOff()
    {
        _fm?.NoteOff();
        if (_x) NoteOffX();
    }

    public void Frame(Instrument inst, FrameParams p)
    {
        if (_x) { FrameX(inst, p); return; }
        if (_gen == Gen.Fm) { _fm!.Frame(inst, p); return; }

        double f = Math.Min(p.Freq, _sr * 0.45);
        _inc = f / _sr;
        switch (_gen)
        {
            case Gen.Pulse:
            {
                double pw = _fixedPw > 0 ? _fixedPw
                    : inst.PulseWidth > 0 ? inst.PulseWidth
                    : p.Duty switch { 0 => 12.5, 1 => 25, 3 => 75, _ => 50 };
                if (inst.PwmDepth > 0)
                {
                    double ph = (_frames / 60.0 * inst.PwmRate) % 1.0;
                    pw += inst.PwmDepth * (4 * Math.Abs(ph - 0.5) - 1);
                }
                _pwTarget = Math.Clamp(pw, 3, 97) / 100.0;
                if (_first) _pw = _pwTarget;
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
        if (_first) _fast = true;                       // note start: reach the level within ~1 ms (keeps drums punchy)
        else { _fast = false; _volStep = (_target - _vol) / _spf; _ramp = _spf; } // afterwards: glide across the frame
        _first = false;
        _frames++;
    }

    static double Blep(double t, double dt)
    {
        if (t < dt) { t /= dt; return t + t - t * t - 1; }
        if (t > 1 - dt) { t = (t - 1) / dt; return t * t + t + t + 1; }
        return 0;
    }

    float Smp(int i)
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
        if (_x) { NextStereo(out float xl, out float xr); return (xl + xr) * 0.5f; }
        double s;
        switch (_gen)
        {
            case Gen.Fm: return _fm!.Next();
            case Gen.Pulse:
            {
                _pw += (_pwTarget - _pw) * 0.004;
                double t = _phase, t2 = t - _pw;
                if (t2 < 0) t2 += 1;
                s = (t < _pw ? 1 : -1) + Blep(t, _inc) - Blep(t2, _inc) - (2 * _pw - 1);
                s *= 0.9;
                break;
            }
            case Gen.Saw: s = (2 * _phase - 1 - Blep(_phase, _inc)) * 0.9; break;
            case Gen.Triangle: s = 1 - 4 * Math.Abs(_phase - 0.5); break;
            case Gen.Sine: s = Math.Sin(2 * Math.PI * _phase); break;
            case Gen.Step: s = _step!.Next(); break;
            case Gen.Sample:
            {
                if (_smpDone) return 0f;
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
            default: return 0f;
        }
        _phase += _inc;
        if (_phase >= 1) _phase -= 1;

        if (_fast) _vol += (_target - _vol) * 0.03;
        else if (_ramp > 0) { _vol += _volStep; _ramp--; }
        return (float)(s * _vol);
    }
}
