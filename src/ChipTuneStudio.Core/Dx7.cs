using System.Text;
using static ChipTuneStudio.Core.SynthFeatures;

namespace ChipTuneStudio.Core;

/// <summary>
/// Six-operator phase-modulation voice in the style of the Yamaha DX7: the 32 DX7 algorithms (incl. the feedback
/// loops), the 0.75 dB/step output level curve, 4-rate / 4-level envelope generators with DX-like timing (linear
/// in dB while falling, exponential approach while rising), velocity sensitivity, keyboard rate and level scaling,
/// pitch EG and an LFO with delay, pitch and amplitude modulation. Envelopes and pitch are updated every 16 samples
/// and interpolated. Not emulated: the "equal levels = timed delay" EG quirk and the DAC's 12-bit companding.
/// </summary>
public sealed class DxVoice
{
    const int Ctl = 16;                    // control interval in samples
    const double ModCycles = 13.12 / (2 * Math.PI); // modulation index of an operator at output level 99, in cycles
    const double OutGain = 0.8;            // one carrier at full level
    const double LevelFloor = 16, LevelMax = 3872, AttackTop = 17 * 256, AttackJump = 1716; // EG units: 256 per 6 dB

    static readonly int[] LevelLut = { 0, 5, 9, 13, 17, 20, 23, 25, 27, 29, 31, 33, 35, 37, 39, 41, 42, 43, 45, 46 };
    static readonly int[] VelocityData =
    {
        0, 70, 86, 97, 106, 114, 121, 126, 132, 138, 142, 148, 152, 156, 160, 163, 166, 170, 173, 174, 178, 181, 184, 186,
        189, 190, 194, 196, 198, 200, 202, 205, 206, 209, 211, 214, 216, 218, 220, 222, 224, 225, 227, 229, 230, 232, 233,
        235, 237, 238, 240, 241, 242, 243, 244, 246, 246, 248, 249, 250, 251, 252, 253, 254
    };
    static readonly int[] ExpScale =
    {
        0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 11, 14, 16, 19, 23, 27, 33, 39, 47, 56, 66, 80, 94, 110, 126, 142, 158, 174, 190, 206, 222, 238, 250
    };
    static readonly int[] PitchModSensTab = { 0, 10, 20, 33, 55, 92, 153, 255 };
    static readonly double[] AmpModSensTab = { 0, 0.26, 0.43, 1.0 };
    // pitch EG level 0..50 -> offset in 1/32 octave (mirrored for 50..99)
    static readonly int[] PitchLevelTab =
    {
        -128, -116, -104, -95, -85, -76, -68, -61, -56, -52, -49, -46, -43, -41, -39, -37, -35, -33, -32, -31, -30, -29, -28,
        -27, -26, -25, -24, -23, -22, -21, -20, -19, -18, -17, -16, -15, -14, -13, -12, -11, -10, -9, -8, -7, -6, -5, -4, -3, -2, -1, 0
    };
    static readonly int[] PitchRateTab =
    {
        1, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13, 14, 14, 15, 16, 16, 17, 18, 18, 19, 20,
        21, 22, 23, 24, 25, 26, 27, 28, 30, 31, 33, 34, 36, 37, 38, 39, 41, 42, 44, 46, 47, 49, 51, 53, 54, 56, 58, 60, 62, 64,
        66, 68, 70, 72, 74, 76, 79, 82, 85, 88, 91, 94, 98, 102, 106, 110, 115, 120, 125, 130, 135, 141, 147, 153, 159, 165,
        171, 178, 185, 193, 202, 211, 232, 243, 254, 255
    };

    // ---- the 32 algorithms: "modulator>carrier" routes, the carriers, and the feedback loop (from operator -> into operator)
    static readonly (string Routes, string Carriers, int FbFrom, int FbTo)[] AlgSpec =
    {
        ("2>1 6>5 5>4 4>3", "1 3", 6, 6),          // 1
        ("2>1 6>5 5>4 4>3", "1 3", 2, 2),          // 2
        ("3>2 2>1 6>5 5>4", "1 4", 6, 6),          // 3
        ("3>2 2>1 6>5 5>4", "1 4", 4, 6),          // 4
        ("2>1 4>3 6>5", "1 3 5", 6, 6),            // 5
        ("2>1 4>3 6>5", "1 3 5", 5, 6),            // 6
        ("2>1 4>3 5>3 6>5", "1 3", 6, 6),          // 7
        ("2>1 4>3 5>3 6>5", "1 3", 4, 4),          // 8
        ("2>1 4>3 5>3 6>5", "1 3", 2, 2),          // 9
        ("3>2 2>1 5>4 6>4", "1 4", 3, 3),          // 10
        ("3>2 2>1 5>4 6>4", "1 4", 6, 6),          // 11
        ("2>1 4>3 5>3 6>3", "1 3", 2, 2),          // 12
        ("2>1 4>3 5>3 6>3", "1 3", 6, 6),          // 13
        ("2>1 4>3 5>4 6>4", "1 3", 6, 6),          // 14
        ("2>1 4>3 5>4 6>4", "1 3", 2, 2),          // 15
        ("2>1 3>1 5>1 4>3 6>5", "1", 6, 6),        // 16
        ("2>1 3>1 5>1 4>3 6>5", "1", 2, 2),        // 17
        ("2>1 3>1 4>1 5>4 6>5", "1", 3, 3),        // 18
        ("3>2 2>1 6>4 6>5", "1 4 5", 6, 6),        // 19
        ("3>1 3>2 5>4 6>4", "1 2 4", 3, 3),        // 20
        ("3>1 3>2 6>4 6>5", "1 2 4 5", 3, 3),      // 21
        ("2>1 6>3 6>4 6>5", "1 3 4 5", 6, 6),      // 22
        ("3>2 6>4 6>5", "1 2 4 5", 6, 6),          // 23
        ("6>3 6>4 6>5", "1 2 3 4 5", 6, 6),        // 24
        ("6>4 6>5", "1 2 3 4 5", 6, 6),            // 25
        ("3>2 5>4 6>4", "1 2 4", 6, 6),            // 26
        ("3>2 5>4 6>4", "1 2 4", 3, 3),            // 27
        ("2>1 5>4 4>3", "1 3 6", 5, 5),            // 28
        ("4>3 6>5", "1 2 3 5", 6, 6),              // 29
        ("5>4 4>3", "1 2 3 6", 5, 5),              // 30
        ("6>5", "1 2 3 4 5", 6, 6),                // 31
        ("", "1 2 3 4 5 6", 6, 6),                 // 32
    };

    const int SinSize = 4096;
    static readonly double[] SinTab = new double[SinSize + 1]; // one cycle, linearly interpolated (error below -120 dB)
    static readonly int[][] ModMask = new int[32][]; // [alg][op] = bit mask of the operators modulating op
    static readonly int[] CarrierMask = new int[32];

    static DxVoice()
    {
        for (int i = 0; i <= SinSize; i++) SinTab[i] = Math.Sin(2 * Math.PI * i / SinSize);
        for (int a = 0; a < 32; a++)
        {
            ModMask[a] = new int[6];
            foreach (var r in AlgSpec[a].Routes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                ModMask[a][r[2] - '1'] |= 1 << (r[0] - '1');
            foreach (var c in AlgSpec[a].Carriers.Split(' ')) CarrierMask[a] |= 1 << (c[0] - '1');
        }
    }

    /// <summary>Human-readable routing of an algorithm (1..32), e.g. "carriers 1 3; 2>1 6>5 5>4 4>3; feedback 6".</summary>
    public static string DescribeAlgorithm(int algorithm)
    {
        var s = AlgSpec[Math.Clamp(algorithm, 1, 32) - 1];
        string fb = s.FbFrom == s.FbTo ? $"feedback {s.FbFrom}" : $"feedback {s.FbFrom}>{s.FbTo}";
        return $"carriers {s.Carriers}; {(s.Routes.Length > 0 ? s.Routes + "; " : "")}{fb}";
    }

    /// <summary>True if operator <paramref name="op"/> (1..6) is a carrier (heard directly) in the algorithm (1..32).</summary>
    public static bool IsCarrier(int algorithm, int op) => (CarrierMask[Math.Clamp(algorithm, 1, 32) - 1] >> (op - 1) & 1) != 0;

    /// <summary>True if at least one carrier of the patch has an output level above 0.</summary>
    public static bool HasAudibleCarrier(DxPatch p)
    {
        if (p.Operators == null) return false;
        for (int i = 0; i < Math.Min(6, p.Operators.Count); i++)
            if (p.Operators[i] is { OutputLevel: > 0 } && IsCarrier(p.Algorithm, i + 1)) return true;
        return false;
    }

    static int ScaleOutLevel(int l) => l >= 20 ? 28 + l : LevelLut[Math.Max(0, l)];

    static int ScaleCurve(int group, int depth, int curve)
    {
        int scale = curve is 0 or 3
            ? (group * depth * 329) >> 12
            : (ExpScale[Math.Min(group, ExpScale.Length - 1)] * depth * 329) >> 15;
        return curve < 2 ? -scale : scale;
    }

    static int ScaleLevel(int note, DxOperator op)
    {
        int offset = note - Math.Clamp(op.BreakPoint, 0, 99) - 21;
        return offset >= 0
            ? ScaleCurve((offset + 1) / 3, Math.Clamp(op.RightDepth, 0, 99), Math.Clamp(op.RightCurve, 0, 3))
            : ScaleCurve((1 - offset) / 3, Math.Clamp(op.LeftDepth, 0, 99), Math.Clamp(op.LeftCurve, 0, 3));
    }

    static int ScaleVelocity(int velocity, int sens)
    {
        int v = VelocityData[Math.Clamp(velocity, 0, 127) >> 1] - 239;
        return ((sens * v + 7) >> 3) << 4;
    }

    // ------------------------------------------------------------------ voice state

    readonly double _sr, _rateScale;
    readonly double[] _phase = new double[6], _inc = new double[6], _gain = new double[6], _gainStep = new double[6], _out = new double[6];
    readonly double[] _lv = new double[6], _ratio = new double[6], _fixedHz = new double[6], _ams = new double[6];
    readonly double[,] _target = new double[6, 4], _slope = new double[6, 4], _atkExp = new double[6, 4];
    readonly int[] _stage = new int[6];     // 0..2 key-down segments, 3 release, 4 finished
    readonly bool[] _rising = new bool[6], _held = new bool[6], _on = new bool[6];
    int[] _mods = ModMask[0];
    int _carriers, _fbFrom, _fbTo, _cnt;
    double _fbScale, _fb1, _fb2, _vol, _volTarget, _freq, _freqTarget, _transpose;
    bool _first, _keyDown, _smooth;

    // pitch EG
    readonly double[] _pLevel = new double[4], _pRate = new double[4];
    double _pitch;
    int _pStage;
    bool _pitchEg;

    // LFO
    double _lfoPhase, _lfoInc, _lfoFade, _lfoDelay, _lfoFadeInc, _lfoHold, _pmDepth, _amDepth;
    int _lfoWave;
    uint _rng = 0x2545F491;

    public DxVoice(double sampleRate)
    {
        _sr = sampleRate;
        _rateScale = 44100.0 / sampleRate;
    }

    /// <param name="velocity">Key velocity 0..127.</param>
    public void NoteOn(DxPatch patch, int pitch, int velocity)
    {
        int alg = Math.Clamp(patch.Algorithm, 1, 32) - 1;
        _mods = ModMask[alg];
        _carriers = CarrierMask[alg];
        _fbFrom = AlgSpec[alg].FbFrom - 1;
        _fbTo = AlgSpec[alg].FbTo - 1;
        int fb = Math.Clamp(patch.Feedback, 0, 7);
        _fbScale = fb == 0 ? 0 : Math.Pow(2, fb - 8) * ModCycles;
        _transpose = Math.Pow(2, (Math.Clamp(patch.Transpose, 0, 48) - 24) / 12.0);
        int note = Math.Clamp(pitch + Math.Clamp(patch.Transpose, 0, 48) - 24, 0, 127);
        bool sync = patch.OscKeySync;

        for (int i = 0; i < 6; i++)
        {
            var op = patch.Operators != null && i < patch.Operators.Count ? patch.Operators[i] : null;
            _gain[i] = 0; _gainStep[i] = 0; _out[i] = 0; _lv[i] = 0; _held[i] = false;
            if (sync) _phase[i] = 0;
            int ol = op == null ? 0 : Math.Clamp(op.OutputLevel, 0, 99);
            _on[i] = ol > 0;
            if (op == null || ol == 0) { _stage[i] = 4; _ratio[i] = 1; _fixedHz[i] = 0; continue; }

            int coarse = Math.Clamp(op.Coarse, 0, 31), fine = Math.Clamp(op.Fine, 0, 99);
            double det = Math.Pow(2, Math.Clamp(op.Detune, -7, 7) / 1200.0);
            if (op.Mode == 1) { _fixedHz[i] = Math.Pow(10, (coarse & 3) + fine / 100.0) * det; _ratio[i] = 0; }
            else { _fixedHz[i] = 0; _ratio[i] = (coarse == 0 ? 0.5 : coarse) * (1 + fine / 100.0) * det; }
            _ams[i] = AmpModSensTab[Math.Clamp(op.AmpModSens, 0, 3)];

            int outLevel = Math.Min(127, ScaleOutLevel(ol) + ScaleLevel(note, op)) * 32 + ScaleVelocity(velocity, Math.Clamp(op.VelocitySens, 0, 7));
            int rsDelta = (Math.Clamp(op.RateScaling, 0, 7) * Math.Clamp(note / 3 - 7, 0, 31)) >> 3;
            for (int s = 0; s < 4; s++)
            {
                int level = At(op.Levels, s, s == 3 ? 0 : 99), rate = At(op.Rates, s, 99);
                _target[i, s] = Math.Max(LevelFloor, ScaleOutLevel(level) * 32 + outLevel - 4256);
                int q = Math.Min(63, ((rate * 41) >> 6) + rsDelta);
                double k = (4 + (q & 3)) * Math.Pow(2, 2 + (q >> 2)) / 16777216.0 * _rateScale; // 6 dB units per sample
                _slope[i, s] = k * 256 * Ctl;
                _atkExp[i, s] = Math.Exp(-k * Ctl);
            }
            _stage[i] = 0;
            _rising[i] = _target[i, 0] > _lv[i];
        }

        // pitch EG
        _pitchEg = false;
        for (int s = 0; s < 4; s++)
        {
            int l = At(patch.PitchLevels, s, 50);
            _pLevel[s] = (l <= 50 ? PitchLevelTab[l] : -PitchLevelTab[100 - l]) * 12 / 32.0; // semitones
            _pRate[s] = PitchRateTab[At(patch.PitchRates, s, 99)] * 1.502 * 12 / 32.0 * Ctl / _sr; // semitones per control tick
            if (l != 50) _pitchEg = true;
        }
        _pitch = _pLevel[3];
        _pStage = 0;

        // LFO
        int speed = Math.Clamp(patch.LfoSpeed, 0, 99);
        int sr = speed == 0 ? 1 : (165 * speed) >> 6;
        sr *= sr < 160 ? 11 : 11 + ((sr - 160) >> 4);
        _lfoInc = sr * 25190424.0 / 4294967296.0 * Ctl / _sr; // cycles per control tick
        _lfoWave = Math.Clamp(patch.LfoWave, 0, 5);
        if (patch.LfoSync) _lfoPhase = 0;
        int a = 99 - Math.Clamp(patch.LfoDelay, 0, 99);
        if (a == 99) { _lfoDelay = 0; _lfoFade = 1; _lfoFadeInc = 0; }
        else
        {
            a = (16 + (a & 15)) << (1 + (a >> 4));
            _lfoDelay = 170.5 / a * _sr / Ctl;                                    // control ticks before the fade-in starts
            _lfoFade = 0;
            _lfoFadeInc = 1 / (170.5 / Math.Max(0x80, a & 0xff80) * _sr / Ctl);
        }
        _pmDepth = Math.Clamp(patch.LfoPmd, 0, 99) / 99.0 * PitchModSensTab[Math.Clamp(patch.PitchModSens, 0, 7)] / 255.0 * 12; // semitones
        _amDepth = Math.Clamp(patch.LfoAmd, 0, 99) / 99.0 * (30 / 6.0206 * 256);  // EG units at ampModSens 3

        _fb1 = _fb2 = 0;
        _first = true; _keyDown = true; _cnt = 0;
    }

    public void NoteOff()
    {
        if (!_keyDown) return;
        _keyDown = false;
        for (int i = 0; i < 6; i++)
        {
            if (!_on[i]) continue;
            _stage[i] = 3; _held[i] = false;
            _rising[i] = _target[i, 3] > _lv[i];
        }
        _pStage = 3;
    }

    /// <summary>60 Hz driver update: note frequency (after arpeggio / vibrato / bend) and note volume 0..1.</summary>
    public void Frame(double freq, double volume, bool smoothPitch)
    {
        _freqTarget = Math.Clamp(freq, 0.01, _sr) * _transpose;
        _volTarget = volume;
        _smooth = smoothPitch;
        if (_first) { _freq = _freqTarget; _vol = _volTarget; _first = false; }
        else if (!smoothPitch) _freq = _freqTarget;
    }

    public bool IsSilent
    {
        get
        {
            for (int i = 0; i < 6; i++)
            {
                if (!_on[i] || (_carriers >> i & 1) == 0) continue;
                if (_gain[i] >= 1e-4 || _lv[i] > 1100) return false;
                if (_stage[i] >= 4) continue;
                // still silent, but a later envelope segment may bring the carrier up
                for (int s = _stage[i]; s < (_keyDown ? 3 : 4); s++)
                    if (_target[i, s] > 1100) return false;
            }
            return true;
        }
    }

    void AdvanceEg(int i)
    {
        int st = _stage[i];
        if (st >= 4 || _held[i]) return;
        double t = _target[i, st], lv = _lv[i];
        if (_rising[i])
        {
            if (lv < AttackJump) lv = Math.Min(AttackJump, t);
            lv = AttackTop - (AttackTop - lv) * _atkExp[i, st];
            if (lv >= t) lv = t;
        }
        else
        {
            lv -= _slope[i, st];
            if (lv <= t) lv = t;
        }
        _lv[i] = lv;
        while (lv == t)
        {
            if (st == 2) { _held[i] = true; break; }   // sustain
            if (st == 3) { _stage[i] = 4; break; }      // release finished
            _stage[i] = ++st;
            t = _target[i, st];
            _rising[i] = t > lv;
        }
    }

    void Control()
    {
        _cnt = Ctl;
        // LFO
        double pm = 0, am = 0;
        if (_pmDepth != 0 || _amDepth != 0)
        {
            _lfoPhase += _lfoInc;
            if (_lfoPhase >= 1)
            {
                _lfoPhase -= Math.Floor(_lfoPhase);
                _rng = _rng * 1664525 + 1013904223;
                _lfoHold = (_rng >> 8) / 8388608.0 - 1;
            }
            double ph = _lfoPhase;
            double v = _lfoWave switch
            {
                0 => ph < 0.5 ? 4 * ph - 1 : 3 - 4 * ph,
                1 => 1 - 2 * ph,
                2 => 2 * ph - 1,
                3 => ph < 0.5 ? 1 : -1,
                4 => Math.Sin(2 * Math.PI * ph),
                _ => _lfoHold,
            };
            if (_lfoDelay > 0) _lfoDelay--;
            else if (_lfoFade < 1) _lfoFade = Math.Min(1, _lfoFade + _lfoFadeInc);
            pm = v * _lfoFade * _pmDepth;
            am = (1 - v) * 0.5 * _lfoFade * _amDepth;
        }

        // pitch EG
        if (_pitchEg && _pStage < 4)
        {
            double t = _pLevel[_pStage], r = _pRate[_pStage];
            if (_pitch < t) _pitch = Math.Min(t, _pitch + r); else _pitch = Math.Max(t, _pitch - r);
            if (_pitch == t && _pStage != 2) _pStage = _pStage == 3 ? 4 : _pStage + 1;
        }

        if (_smooth) _freq += (_freqTarget - _freq) * 0.08; // ~4.5 ms
        double semis = (_pitchEg ? _pitch : 0) + pm;
        double f = semis == 0 ? _freq : _freq * Math.Pow(2, semis / 12.0);
        double nyq = _sr * 0.45;

        for (int i = 0; i < 6; i++)
        {
            if (!_on[i]) continue;
            AdvanceEg(i);
            double fi = _fixedHz[i] > 0 ? _fixedHz[i] : f * _ratio[i];
            _inc[i] = fi / _sr;
            double lv = _lv[i] - am * _ams[i];
            double g = lv <= LevelFloor || fi >= nyq ? 0 : Math.Pow(2, (lv - LevelMax) / 256.0);
            _gainStep[i] = (g - _gain[i]) / Ctl;
        }
    }

    public float Next()
    {
        if (--_cnt <= 0) Control();
        double fb = (_fb1 + _fb2) * 0.5 * _fbScale, sum = 0;
        var mods = _mods;
        for (int i = 5; i >= 0; i--)
        {
            if (!_on[i]) continue;
            double g = _gain[i] += _gainStep[i];
            double ph = _phase[i] + _inc[i];
            if (ph >= 1) ph -= (int)ph;
            _phase[i] = ph;
            if (g <= 0) { _out[i] = 0; }
            else
            {
                double mod = 0;
                int m = mods[i];
                if (m != 0)
                    for (int j = i + 1; j < 6; j++)
                        if ((m >> j & 1) != 0) mod += _out[j];
                mod *= ModCycles;
                if (i == _fbTo) mod += fb;
                double x = ph + mod;
                x = (x - Math.Floor(x)) * SinSize;
                int xi = (int)x;
                double s0 = SinTab[xi];
                _out[i] = (s0 + (SinTab[xi + 1] - s0) * (x - xi)) * g;
            }
            if (i == _fbFrom) { _fb2 = _fb1; _fb1 = _out[i]; }
            if ((_carriers >> i & 1) != 0) sum += _out[i];
        }
        _vol += (_volTarget - _vol) * 0.02;
        return (float)(sum * OutGain * _vol);
    }
}

/// <summary>
/// Yamaha DX7 voice SysEx: the 32-voice bulk dump (4104 bytes, F0 43 0n 09 20 00 + 32 packed 128-byte voices +
/// checksum + F7) and the single-voice dump (163 bytes, F0 43 0n 00 01 1B + 155 bytes + checksum + F7).
/// </summary>
public static class DxSysex
{
    /// <summary>Parse every voice found in the data. Never throws for malformed data: problems are returned as warnings.</summary>
    public static List<(string name, DxPatch patch)> Parse(byte[] data) => Parse(data, out _);

    /// <summary>Parse every voice found in the data (several SysEx messages may follow one another). A wrong checksum
    /// or a missing F7 only adds a warning; a raw headerless 4096-byte bank is accepted too.</summary>
    public static List<(string name, DxPatch patch)> Parse(byte[] data, out List<string> warnings)
    {
        var res = new List<(string, DxPatch)>();
        warnings = new List<string>();
        if (data == null || data.Length == 0) { warnings.Add("The file is empty"); return res; }
        if (data.Length == 4096 && data[0] != 0xF0)
        {
            for (int v = 0; v < 32; v++) res.Add(Unpack(data.AsSpan(v * 128, 128)));
            warnings.Add("Raw 4096-byte bank without a SysEx header");
            return res;
        }
        int i = 0, messages = 0;
        while (i < data.Length)
        {
            if (data[i] != 0xF0) { i++; continue; }
            if (i + 6 > data.Length) { warnings.Add($"Truncated SysEx header at offset {i}"); break; }
            if (data[i + 1] != 0x43) { warnings.Add($"SysEx message at offset {i} is not from Yamaha (manufacturer id {data[i + 1]:X2}); skipped"); i = Skip(data, i); continue; }
            int format = data[i + 3], count = (data[i + 4] << 7) | data[i + 5];
            int payload = format == 9 ? 4096 : format == 0 ? 155 : -1;
            if (payload < 0) { warnings.Add($"SysEx message at offset {i} has format {format} (not a DX7 voice dump); skipped"); i = Skip(data, i); continue; }
            if (count != payload) warnings.Add($"SysEx message at offset {i}: byte count {count} differs from the expected {payload}");
            int start = i + 6;
            if (start + payload > data.Length) { warnings.Add($"SysEx message at offset {i} is truncated ({data.Length - start} of {payload} data bytes); skipped"); break; }
            var body = data.AsSpan(start, payload);
            if (start + payload < data.Length)
            {
                if (data[start + payload] != Checksum(body)) warnings.Add($"SysEx message at offset {i}: checksum mismatch (file says {data[start + payload]:X2}, data gives {Checksum(body):X2})");
            }
            else warnings.Add($"SysEx message at offset {i}: checksum byte missing");
            if (start + payload + 1 >= data.Length || data[start + payload + 1] != 0xF7) warnings.Add($"SysEx message at offset {i}: end marker F7 missing");
            if (format == 9) for (int v = 0; v < 32; v++) res.Add(Unpack(body.Slice(v * 128, 128)));
            else res.Add(Unpacked(body));
            messages++;
            i = start + payload + 2;
        }
        if (messages == 0 && warnings.Count == 0) warnings.Add("No DX7 voice SysEx message found");
        return res;
    }

    static int Skip(byte[] d, int i)
    {
        int e = Array.IndexOf(d, (byte)0xF7, i);
        return e < 0 ? d.Length : e + 1;
    }

    /// <summary>DX7 checksum: two's complement of the 7-bit sum of the data bytes.</summary>
    public static byte Checksum(ReadOnlySpan<byte> body)
    {
        int sum = 0;
        foreach (byte b in body) sum += b & 0x7F;
        return (byte)((128 - (sum & 0x7F)) & 0x7F);
    }

    static string Name(ReadOnlySpan<byte> b)
    {
        var sb = new StringBuilder(10);
        foreach (byte c in b) sb.Append(c is >= 32 and < 127 ? (char)c : ' ');
        return sb.ToString().TrimEnd();
    }

    static (string, DxPatch) Unpack(ReadOnlySpan<byte> v)
    {
        var p = new DxPatch();
        var ops = new DxOperator[6];
        for (int k = 0; k < 6; k++) // stored OP6 first
        {
            var o = v.Slice(k * 17, 17);
            ops[5 - k] = new DxOperator
            {
                Rates = new[] { M(o[0], 99), M(o[1], 99), M(o[2], 99), M(o[3], 99) },
                Levels = new[] { M(o[4], 99), M(o[5], 99), M(o[6], 99), M(o[7], 99) },
                BreakPoint = M(o[8], 99), LeftDepth = M(o[9], 99), RightDepth = M(o[10], 99),
                LeftCurve = o[11] & 3, RightCurve = (o[11] >> 2) & 3,
                RateScaling = o[12] & 7, Detune = Math.Clamp((o[12] >> 3) & 15, 0, 14) - 7,
                AmpModSens = o[13] & 3, VelocitySens = (o[13] >> 2) & 7,
                OutputLevel = M(o[14], 99), Mode = o[15] & 1, Coarse = (o[15] >> 1) & 31, Fine = M(o[16], 99),
            };
        }
        p.Operators = ops.ToList();
        p.PitchRates = new[] { M(v[102], 99), M(v[103], 99), M(v[104], 99), M(v[105], 99) };
        p.PitchLevels = new[] { M(v[106], 99), M(v[107], 99), M(v[108], 99), M(v[109], 99) };
        p.Algorithm = (v[110] & 31) + 1;
        p.Feedback = v[111] & 7; p.OscKeySync = (v[111] & 8) != 0;
        p.LfoSpeed = M(v[112], 99); p.LfoDelay = M(v[113], 99); p.LfoPmd = M(v[114], 99); p.LfoAmd = M(v[115], 99);
        p.LfoSync = (v[116] & 1) != 0; p.LfoWave = Math.Min((v[116] >> 1) & 7, 5); p.PitchModSens = (v[116] >> 4) & 7;
        p.Transpose = M(v[117], 48);
        return (Name(v.Slice(118, 10)), p);
    }

    static (string, DxPatch) Unpacked(ReadOnlySpan<byte> v)
    {
        var p = new DxPatch();
        var ops = new DxOperator[6];
        for (int k = 0; k < 6; k++)
        {
            var o = v.Slice(k * 21, 21);
            ops[5 - k] = new DxOperator
            {
                Rates = new[] { M(o[0], 99), M(o[1], 99), M(o[2], 99), M(o[3], 99) },
                Levels = new[] { M(o[4], 99), M(o[5], 99), M(o[6], 99), M(o[7], 99) },
                BreakPoint = M(o[8], 99), LeftDepth = M(o[9], 99), RightDepth = M(o[10], 99),
                LeftCurve = o[11] & 3, RightCurve = o[12] & 3, RateScaling = o[13] & 7,
                AmpModSens = o[14] & 3, VelocitySens = o[15] & 7, OutputLevel = M(o[16], 99),
                Mode = o[17] & 1, Coarse = o[18] & 31, Fine = M(o[19], 99), Detune = M(o[20], 14) - 7,
            };
        }
        p.Operators = ops.ToList();
        p.PitchRates = new[] { M(v[126], 99), M(v[127], 99), M(v[128], 99), M(v[129], 99) };
        p.PitchLevels = new[] { M(v[130], 99), M(v[131], 99), M(v[132], 99), M(v[133], 99) };
        p.Algorithm = (v[134] & 31) + 1;
        p.Feedback = v[135] & 7; p.OscKeySync = (v[136] & 1) != 0;
        p.LfoSpeed = M(v[137], 99); p.LfoDelay = M(v[138], 99); p.LfoPmd = M(v[139], 99); p.LfoAmd = M(v[140], 99);
        p.LfoSync = (v[141] & 1) != 0; p.LfoWave = M(v[142], 5); p.PitchModSens = v[143] & 7;
        p.Transpose = M(v[144], 48);
        return (Name(v.Slice(145, 10)), p);
    }

    static int M(byte b, int max) => Math.Min(b & 0x7F, max);

    // ------------------------------------------------------------------ encoding (export, and the parser's round-trip test)

    static DxOperator OpOf(DxPatch p, int i) => p.Operators != null && i < p.Operators.Count && p.Operators[i] != null ? p.Operators[i] : new DxOperator();
    static byte B(int v, int max) => (byte)Math.Clamp(v, 0, max);

    static void PutName(Span<byte> dst, string name)
    {
        for (int i = 0; i < 10; i++)
        {
            char c = i < (name?.Length ?? 0) ? name![i] : ' ';
            dst[i] = (byte)(c is >= ' ' and < (char)127 ? c : '?');
        }
    }

    /// <summary>One voice in the packed 128-byte bulk format.</summary>
    public static byte[] PackVoice(string name, DxPatch p)
    {
        var v = new byte[128];
        for (int k = 0; k < 6; k++)
        {
            var op = OpOf(p, 5 - k);
            var o = v.AsSpan(k * 17, 17);
            for (int s = 0; s < 4; s++) { o[s] = B(At(op.Rates, s, 99), 99); o[4 + s] = B(At(op.Levels, s, s == 3 ? 0 : 99), 99); }
            o[8] = B(op.BreakPoint, 99); o[9] = B(op.LeftDepth, 99); o[10] = B(op.RightDepth, 99);
            o[11] = (byte)(B(op.LeftCurve, 3) | B(op.RightCurve, 3) << 2);
            o[12] = (byte)(B(op.RateScaling, 7) | B(op.Detune + 7, 14) << 3);
            o[13] = (byte)(B(op.AmpModSens, 3) | B(op.VelocitySens, 7) << 2);
            o[14] = B(op.OutputLevel, 99);
            o[15] = (byte)(B(op.Mode, 1) | B(op.Coarse, 31) << 1);
            o[16] = B(op.Fine, 99);
        }
        for (int s = 0; s < 4; s++) { v[102 + s] = B(At(p.PitchRates, s, 99), 99); v[106 + s] = B(At(p.PitchLevels, s, 50), 99); }
        v[110] = B(p.Algorithm - 1, 31);
        v[111] = (byte)(B(p.Feedback, 7) | (p.OscKeySync ? 8 : 0));
        v[112] = B(p.LfoSpeed, 99); v[113] = B(p.LfoDelay, 99); v[114] = B(p.LfoPmd, 99); v[115] = B(p.LfoAmd, 99);
        v[116] = (byte)((p.LfoSync ? 1 : 0) | B(p.LfoWave, 5) << 1 | B(p.PitchModSens, 7) << 4);
        v[117] = B(p.Transpose, 48);
        PutName(v.AsSpan(118, 10), name);
        return v;
    }

    /// <summary>32-voice bulk dump (4104 bytes). Fewer than 32 voices are padded with silent init voices; extra ones are dropped.</summary>
    public static byte[] EncodeBulk(IReadOnlyList<(string name, DxPatch patch)> voices, int midiChannel = 0)
    {
        var d = new byte[4104];
        d[0] = 0xF0; d[1] = 0x43; d[2] = (byte)(midiChannel & 15); d[3] = 9; d[4] = 0x20; d[5] = 0;
        for (int i = 0; i < 32; i++)
        {
            var (name, patch) = i < voices.Count ? voices[i] : ("INIT VOICE", new DxPatch());
            PackVoice(name, patch).CopyTo(d, 6 + i * 128);
        }
        d[4102] = Checksum(d.AsSpan(6, 4096));
        d[4103] = 0xF7;
        return d;
    }

    /// <summary>Single-voice dump (163 bytes).</summary>
    public static byte[] EncodeSingle(string name, DxPatch p, int midiChannel = 0)
    {
        var d = new byte[163];
        d[0] = 0xF0; d[1] = 0x43; d[2] = (byte)(midiChannel & 15); d[3] = 0; d[4] = 1; d[5] = 0x1B;
        var v = d.AsSpan(6, 155);
        for (int k = 0; k < 6; k++)
        {
            var op = OpOf(p, 5 - k);
            var o = v.Slice(k * 21, 21);
            for (int s = 0; s < 4; s++) { o[s] = B(At(op.Rates, s, 99), 99); o[4 + s] = B(At(op.Levels, s, s == 3 ? 0 : 99), 99); }
            o[8] = B(op.BreakPoint, 99); o[9] = B(op.LeftDepth, 99); o[10] = B(op.RightDepth, 99);
            o[11] = B(op.LeftCurve, 3); o[12] = B(op.RightCurve, 3); o[13] = B(op.RateScaling, 7);
            o[14] = B(op.AmpModSens, 3); o[15] = B(op.VelocitySens, 7); o[16] = B(op.OutputLevel, 99);
            o[17] = B(op.Mode, 1); o[18] = B(op.Coarse, 31); o[19] = B(op.Fine, 99); o[20] = B(op.Detune + 7, 14);
        }
        for (int s = 0; s < 4; s++) { v[126 + s] = B(At(p.PitchRates, s, 99), 99); v[130 + s] = B(At(p.PitchLevels, s, 50), 99); }
        v[134] = B(p.Algorithm - 1, 31); v[135] = B(p.Feedback, 7); v[136] = (byte)(p.OscKeySync ? 1 : 0);
        v[137] = B(p.LfoSpeed, 99); v[138] = B(p.LfoDelay, 99); v[139] = B(p.LfoPmd, 99); v[140] = B(p.LfoAmd, 99);
        v[141] = (byte)(p.LfoSync ? 1 : 0); v[142] = B(p.LfoWave, 5); v[143] = B(p.PitchModSens, 7); v[144] = B(p.Transpose, 48);
        PutName(v.Slice(145, 10), name);
        d[161] = Checksum(v);
        d[162] = 0xF7;
        return d;
    }

    /// <summary>Wrap a patch as a studio-console instrument (id 0: assign one before adding it to a song).</summary>
    public static Instrument ToInstrument(string name, DxPatch patch) => new() { Name = name, For = "synth", Dx = patch };
}
