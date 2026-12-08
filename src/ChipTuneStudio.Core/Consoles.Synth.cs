using System.Text.Json.Nodes;

namespace ChipTuneStudio.Core;

// Studio-console presets that use the synth features: original DX7-style FM patches and analog-style
// (filter / unison) patches. They are appended to the studio instrument list, after the classic instruments.
public static partial class Consoles
{
    /// <summary>DX operator: coarse, fine, detune, output level, R1..R4, L1..L4, velocity sens, rate scaling, amp mod sens.</summary>
    static DxOperator O(int coarse, int fine, int detune, int level, int r1, int r2, int r3, int r4, int l1, int l2, int l3, int l4,
        int vs = 0, int rs = 0, int ams = 0) => new()
    {
        Coarse = coarse, Fine = fine, Detune = detune, OutputLevel = level,
        Rates = new[] { r1, r2, r3, r4 }, Levels = new[] { l1, l2, l3, l4 },
        VelocitySens = vs, RateScaling = rs, AmpModSens = ams,
    };

    /// <param name="trim">Output-level steps (0.75 dB each) taken off every carrier, to match the loudness of the other instruments.</param>
    static Instrument Dx(string name, int alg, int fb, int trim, DxOperator[] ops, Action<DxPatch>? g = null, Action<Instrument>? f = null)
    {
        var patch = new DxPatch { Algorithm = alg, Feedback = fb, Operators = ops.ToList() };
        for (int i = 0; i < ops.Length; i++)
            if (DxVoice.IsCarrier(alg, i + 1)) ops[i].OutputLevel = Math.Clamp(ops[i].OutputLevel - trim, 0, 99);
        g?.Invoke(patch);
        var ins = new Instrument { Name = name, For = "synth", Dx = patch };
        f?.Invoke(ins);
        return ins;
    }

    static void Lfo(DxPatch p, int speed, int delay, int pmd, int pms, int amd = 0, int wave = 0)
    {
        p.LfoSpeed = speed; p.LfoDelay = delay; p.LfoPmd = pmd; p.PitchModSens = pms; p.LfoAmd = amd; p.LfoWave = wave;
    }

    /// <summary>Original patches in the classic DX7 styles (not ROM data).</summary>
    static IEnumerable<Instrument> DxSet()
    {
        yield return Dx("DX E.Piano", 5, 5, 4, new[]
        {
            O(1, 0, 0, 99, 94, 30, 24, 62, 99, 90, 0, 0, 2, 2),
            O(12, 0, 0, 54, 97, 58, 32, 70, 99, 60, 0, 0, 6, 3),
            O(1, 0, 7, 89, 92, 26, 22, 50, 99, 92, 0, 0, 2, 2),
            O(1, 0, 0, 80, 92, 36, 26, 50, 99, 86, 0, 0, 5, 2),
            O(1, 0, -5, 84, 92, 24, 22, 48, 99, 93, 0, 0, 1, 2),
            O(1, 0, 5, 74, 92, 32, 24, 48, 99, 88, 0, 0, 5, 2),
        });
        yield return Dx("DX Tine Piano", 5, 3, 7, new[]
        {
            O(1, 0, 0, 99, 96, 34, 24, 60, 99, 88, 0, 0, 3, 2),
            O(10, 0, 0, 60, 98, 64, 42, 72, 99, 48, 0, 0, 7, 4),
            O(1, 0, 7, 86, 95, 30, 23, 54, 99, 90, 0, 0, 2, 2),
            O(2, 0, 0, 68, 95, 42, 28, 54, 99, 70, 0, 0, 6, 3),
            O(1, 0, -4, 80, 95, 30, 23, 54, 99, 90, 0, 0, 2, 2),
            O(3, 0, 0, 62, 95, 46, 30, 54, 99, 60, 0, 0, 5, 3),
        });
        yield return Dx("DX Bell", 5, 2, 2, new[]
        {
            O(1, 0, 0, 99, 98, 36, 22, 32, 99, 90, 0, 0, 2, 2),
            O(3, 17, 0, 76, 98, 42, 26, 32, 99, 80, 0, 0, 4, 2),
            O(2, 0, 5, 92, 98, 44, 26, 34, 99, 82, 0, 0, 2, 2),
            O(7, 6, 0, 68, 98, 50, 30, 34, 99, 62, 0, 0, 5, 2),
            O(4, 0, -5, 84, 99, 50, 32, 36, 99, 66, 0, 0, 3, 2),
            O(11, 0, 0, 62, 99, 58, 38, 36, 99, 44, 0, 0, 6, 2),
        });
        yield return Dx("DX Tubular Bell", 5, 4, 5, new[]
        {
            O(1, 0, 6, 99, 96, 32, 20, 30, 99, 92, 0, 0, 2, 1),
            O(2, 75, 0, 74, 96, 38, 24, 30, 99, 84, 0, 0, 3, 1),
            O(1, 0, -6, 86, 96, 32, 20, 30, 99, 92, 0, 0, 2, 1),
            O(2, 75, 3, 72, 96, 38, 24, 30, 99, 84, 0, 0, 3, 1),
            O(2, 0, 0, 84, 99, 50, 30, 36, 99, 60, 0, 0, 3, 1),
            O(4, 40, 0, 68, 99, 58, 36, 36, 99, 40, 0, 0, 5, 1),
        });
        yield return Dx("DX Marimba", 5, 0, 0, new[]
        {
            O(1, 0, 0, 99, 99, 56, 37, 48, 99, 87, 0, 0, 2, 3),
            O(4, 0, 0, 72, 99, 66, 48, 48, 99, 50, 0, 0, 5, 3),
            O(1, 0, 3, 88, 99, 58, 38, 48, 99, 84, 0, 0, 2, 3),
            O(10, 0, 0, 60, 99, 80, 60, 48, 99, 0, 0, 0, 6, 3),
            O(0, 0, 0, 86, 99, 54, 36, 48, 99, 88, 0, 0, 1, 3),
            O(3, 0, 0, 50, 99, 70, 50, 48, 99, 30, 0, 0, 4, 3),
        });
        yield return Dx("DX Vibes", 5, 0, 2, new[]
        {
            O(1, 0, 0, 99, 97, 40, 22, 40, 99, 92, 0, 0, 2, 2, 2),
            O(4, 0, 0, 62, 97, 52, 30, 40, 99, 66, 0, 0, 5, 2),
            O(1, 0, 6, 86, 97, 40, 22, 40, 99, 92, 0, 0, 2, 2, 2),
            O(10, 0, 0, 46, 99, 68, 42, 40, 99, 28, 0, 0, 6, 3),
            O(2, 0, 0, 74, 98, 46, 30, 40, 99, 76, 0, 0, 2, 2, 2),
            O(1, 0, 0, 50, 98, 50, 34, 40, 99, 60, 0, 0, 3, 2),
        }, p => Lfo(p, 38, 0, 0, 0, 30, 4));
        yield return Dx("DX Bass", 16, 5, 0, new[]
        {
            O(1, 0, 0, 99, 99, 40, 28, 64, 99, 95, 88, 0, 1, 1),
            O(1, 0, 0, 76, 99, 56, 36, 60, 99, 62, 34, 0, 5, 1),
            O(1, 0, 1, 68, 99, 50, 32, 60, 99, 72, 44, 0, 3, 1),
            O(2, 0, 0, 60, 99, 62, 42, 60, 99, 40, 0, 0, 5, 1),
            O(0, 0, 0, 64, 99, 46, 32, 60, 99, 80, 60, 0, 2, 1),
            O(1, 0, 0, 56, 99, 60, 42, 60, 99, 50, 0, 0, 4, 1),
        });
        yield return Dx("DX Slap Bass", 17, 6, 0, new[]
        {
            O(1, 0, 0, 99, 99, 46, 32, 66, 99, 93, 82, 0, 2, 1),
            O(1, 0, 0, 84, 99, 64, 42, 60, 99, 54, 24, 0, 6, 1),
            O(3, 0, 0, 70, 99, 70, 52, 60, 99, 34, 0, 0, 6, 1),
            O(5, 0, 0, 66, 99, 76, 58, 60, 99, 0, 0, 0, 7, 1),
            O(1, 0, -1, 58, 99, 52, 32, 60, 99, 70, 50, 0, 3, 1),
            O(2, 0, 0, 52, 99, 62, 42, 60, 99, 40, 0, 0, 4, 1),
        });
        yield return Dx("DX Brass", 22, 7, 5, new[]
        {
            O(1, 0, 0, 99, 62, 44, 30, 58, 99, 97, 95, 0, 2, 1),
            O(1, 0, 0, 74, 56, 40, 30, 58, 99, 88, 82, 0, 5, 1),
            O(1, 0, 7, 86, 64, 44, 30, 58, 99, 97, 95, 0, 2, 1),
            O(1, 0, -4, 82, 64, 44, 30, 58, 99, 97, 95, 0, 2, 1),
            O(2, 0, 0, 78, 60, 44, 30, 58, 99, 95, 92, 0, 2, 1),
            O(1, 0, 0, 78, 52, 38, 30, 58, 99, 86, 80, 0, 5, 1),
        }, p => Lfo(p, 37, 42, 6, 2));
        yield return Dx("DX Strings", 2, 6, 2, new[]
        {
            O(1, 0, 7, 97, 46, 30, 25, 48, 99, 98, 97, 0, 1, 1),
            O(1, 0, 0, 76, 50, 30, 25, 48, 99, 92, 88, 0, 3, 1),
            O(1, 0, -5, 86, 44, 30, 25, 46, 99, 98, 97, 0, 1, 1),
            O(2, 0, 0, 68, 48, 30, 25, 46, 99, 90, 86, 0, 3, 1),
            O(3, 0, 0, 56, 50, 34, 25, 46, 99, 84, 78, 0, 2, 1),
            O(1, 0, 2, 52, 54, 34, 25, 46, 99, 80, 70, 0, 2, 1),
        }, p => Lfo(p, 34, 32, 5, 3));
        yield return Dx("DX Organ", 32, 3, 3, new[]
        {
            O(0, 0, 0, 88, 95, 60, 50, 80, 99, 99, 99, 0),
            O(1, 0, 0, 96, 95, 60, 50, 80, 99, 99, 99, 0),
            O(2, 0, 0, 86, 95, 60, 50, 80, 99, 99, 99, 0),
            O(3, 0, 0, 78, 95, 60, 50, 80, 99, 99, 99, 0),
            O(4, 0, 0, 72, 95, 60, 50, 80, 99, 99, 99, 0),
            O(6, 0, 0, 64, 95, 60, 50, 80, 99, 99, 99, 0),
        }, p => Lfo(p, 42, 0, 4, 2));
        yield return Dx("DX Clav", 3, 4, 0, new[]
        {
            O(1, 0, 0, 99, 99, 50, 30, 72, 99, 92, 74, 0, 2, 2),
            O(1, 0, 0, 82, 99, 58, 34, 72, 99, 78, 50, 0, 5, 2),
            O(3, 0, 0, 70, 99, 68, 40, 72, 99, 56, 0, 0, 6, 2),
            O(2, 0, 2, 88, 99, 52, 32, 72, 99, 86, 60, 0, 2, 2),
            O(4, 0, 0, 76, 99, 62, 38, 72, 99, 62, 24, 0, 5, 2),
            O(6, 0, 0, 64, 99, 74, 46, 72, 99, 34, 0, 0, 6, 2),
        });
        yield return Dx("DX Harp", 7, 2, 3, new[]
        {
            O(1, 0, 0, 99, 99, 46, 29, 40, 99, 90, 0, 0, 2, 2),
            O(2, 0, 0, 60, 99, 60, 38, 40, 99, 50, 0, 0, 5, 2),
            O(1, 0, 5, 90, 99, 44, 28, 38, 99, 88, 0, 0, 2, 2),
            O(3, 0, 0, 56, 99, 66, 42, 38, 99, 36, 0, 0, 5, 2),
            O(1, 0, 0, 54, 99, 56, 36, 38, 99, 54, 0, 0, 3, 2),
            O(5, 0, 0, 50, 99, 74, 50, 38, 99, 0, 0, 0, 6, 2),
        });
        yield return Dx("DX Flute", 19, 7, 2, new[]
        {
            O(1, 0, 0, 99, 58, 40, 30, 56, 99, 97, 95, 0, 2, 0, 1),
            O(1, 0, 0, 56, 60, 50, 30, 56, 99, 70, 60, 0, 3),
            O(2, 0, 0, 38, 70, 50, 30, 56, 99, 60, 50, 0, 2),
            O(2, 0, 0, 60, 56, 40, 30, 56, 99, 92, 88, 0, 2),
            O(1, 0, 7, 72, 58, 40, 30, 56, 99, 92, 88, 0, 1),
            O(5, 0, 0, 86, 90, 66, 40, 60, 99, 58, 48, 0, 3),
        }, p => Lfo(p, 36, 46, 7, 3, 8, 4));
        yield return Dx("DX Glass Pad", 5, 3, 3, new[]
        {
            O(1, 0, 7, 97, 42, 30, 22, 38, 99, 96, 93, 0, 1),
            O(5, 0, 0, 54, 36, 28, 22, 38, 99, 80, 60, 0, 3),
            O(1, 0, -5, 86, 42, 30, 22, 38, 99, 96, 93, 0, 1),
            O(7, 0, 0, 48, 60, 40, 24, 38, 99, 60, 30, 0, 3),
            O(2, 0, 0, 80, 38, 30, 22, 38, 99, 94, 90, 0, 1),
            O(2, 0, -5, 56, 40, 30, 22, 38, 99, 84, 70, 0, 2),
        }, p => Lfo(p, 30, 20, 3, 3));
        yield return Dx("DX Koto", 2, 5, 0, new[]
        {
            O(1, 0, 0, 99, 99, 48, 30, 50, 99, 88, 0, 0, 2, 2),
            O(3, 0, 0, 80, 99, 62, 38, 50, 99, 56, 0, 0, 5, 2),
            O(1, 0, 6, 86, 99, 46, 29, 48, 99, 84, 0, 0, 2, 2),
            O(5, 0, 0, 68, 99, 68, 42, 48, 99, 44, 0, 0, 5, 2),
            O(7, 0, 0, 58, 99, 74, 48, 48, 99, 24, 0, 0, 6, 2),
            O(2, 6, 0, 54, 99, 78, 52, 48, 99, 0, 0, 0, 6, 2),
        }, p => { p.PitchRates = new[] { 99, 72, 50, 50 }; p.PitchLevels = new[] { 53, 50, 50, 50 }; });
        yield return Dx("DX Synth Lead", 18, 6, 3, new[]
        {
            O(1, 0, 0, 99, 90, 50, 40, 66, 99, 98, 96, 0, 2, 1),
            O(1, 0, 2, 78, 88, 50, 40, 66, 99, 90, 84, 0, 4, 1),
            O(2, 0, 0, 72, 88, 54, 40, 66, 99, 86, 80, 0, 4, 1),
            O(1, 0, -2, 66, 86, 50, 40, 66, 99, 88, 80, 0, 3, 1),
            O(3, 0, 0, 58, 90, 60, 40, 66, 99, 70, 60, 0, 4, 1),
            O(1, 0, 0, 50, 90, 60, 40, 66, 99, 70, 50, 0, 3, 1),
        }, p => Lfo(p, 36, 50, 8, 3));
        yield return Dx("DX Harmonica", 1, 5, 1, new[]
        {
            O(1, 0, 0, 96, 66, 40, 30, 60, 99, 97, 95, 0, 2),
            O(3, 0, 0, 70, 62, 44, 30, 60, 99, 88, 80, 0, 4),
            O(2, 0, 0, 88, 62, 40, 30, 60, 99, 97, 95, 0, 2),
            O(1, 0, 2, 72, 60, 44, 30, 60, 99, 88, 82, 0, 4),
            O(4, 0, 0, 52, 66, 50, 30, 60, 99, 76, 66, 0, 3),
            O(1, 0, 0, 42, 70, 50, 30, 60, 99, 70, 60, 0, 3),
        }, p => Lfo(p, 38, 40, 6, 3));
        yield return Dx("DX Log Drum", 5, 0, 0, new[]
        {
            O(1, 0, 0, 99, 99, 56, 36, 48, 99, 86, 0, 0, 2, 2),
            O(1, 41, 0, 72, 99, 66, 46, 48, 99, 44, 0, 0, 6, 2),
            O(0, 0, 0, 90, 99, 52, 34, 48, 99, 88, 0, 0, 1, 2),
            O(2, 70, 0, 58, 99, 74, 54, 48, 99, 20, 0, 0, 5, 2),
            O(3, 0, 0, 66, 99, 64, 50, 48, 99, 40, 0, 0, 2, 2),
            O(9, 0, 0, 50, 99, 84, 64, 48, 99, 0, 0, 0, 7, 2),
        });
        yield return Dx("DX Kalimba", 5, 0, 0, new[]
        {
            O(1, 0, 0, 99, 99, 52, 34, 50, 99, 86, 0, 0, 2, 3),
            O(5, 8, 0, 60, 99, 70, 48, 50, 99, 36, 0, 0, 6, 3),
            O(1, 0, 4, 82, 99, 50, 33, 50, 99, 86, 0, 0, 2, 3),
            O(3, 0, 0, 48, 99, 62, 44, 50, 99, 40, 0, 0, 4, 3),
            O(2, 0, 0, 66, 99, 58, 42, 50, 99, 60, 0, 0, 2, 3),
            O(11, 0, 0, 56, 99, 86, 68, 50, 99, 0, 0, 0, 7, 3),
        });
        yield return Dx("DX Crystal", 5, 1, 0, new[]
        {
            O(2, 0, 0, 94, 99, 44, 28, 36, 99, 88, 0, 0, 3, 2),
            O(7, 0, 0, 62, 99, 54, 34, 36, 99, 64, 0, 0, 5, 2),
            O(1, 0, 6, 96, 99, 40, 26, 34, 99, 90, 0, 0, 2, 2),
            O(9, 0, 0, 54, 99, 60, 38, 34, 99, 48, 0, 0, 6, 2),
            O(4, 0, -6, 80, 99, 48, 32, 36, 99, 72, 0, 0, 3, 2),
            O(14, 0, 0, 50, 99, 68, 44, 36, 99, 34, 0, 0, 6, 2),
        });
        yield return Dx("DX Steel Drum", 7, 3, 0, new[]
        {
            O(1, 0, 0, 99, 98, 46, 30, 44, 99, 88, 0, 0, 3, 2),
            O(2, 0, 3, 72, 98, 54, 34, 44, 99, 62, 0, 0, 5, 2),
            O(2, 0, 0, 88, 98, 48, 32, 44, 99, 84, 0, 0, 3, 2),
            O(3, 34, 0, 60, 98, 60, 38, 44, 99, 46, 0, 0, 5, 2),
            O(1, 0, -3, 56, 98, 54, 36, 44, 99, 60, 0, 0, 3, 2),
            O(5, 60, 0, 46, 99, 74, 50, 44, 99, 0, 0, 0, 6, 2),
        });
        yield return Dx("DX Nylon Guitar", 3, 3, 0, new[]
        {
            O(1, 0, 0, 99, 99, 46, 30, 54, 99, 89, 0, 0, 2, 2),
            O(1, 0, 0, 72, 99, 54, 34, 54, 99, 68, 0, 0, 4, 2),
            O(3, 0, 0, 60, 99, 68, 44, 54, 99, 34, 0, 0, 6, 2),
            O(1, 0, 5, 86, 99, 48, 31, 54, 99, 86, 0, 0, 2, 2),
            O(2, 0, 0, 62, 99, 58, 38, 54, 99, 54, 0, 0, 4, 2),
            O(4, 0, 0, 50, 99, 76, 50, 54, 99, 0, 0, 0, 6, 2),
        });
        yield return Dx("DX Choir Pad", 22, 4, 3, new[]
        {
            O(1, 0, 7, 97, 44, 30, 24, 42, 99, 98, 96, 0, 1),
            O(2, 0, 0, 60, 40, 30, 24, 42, 99, 88, 80, 0, 2),
            O(1, 0, -5, 86, 42, 30, 24, 42, 99, 98, 96, 0, 1),
            O(2, 0, 4, 78, 40, 30, 24, 42, 99, 96, 93, 0, 1),
            O(3, 0, 0, 66, 44, 30, 24, 42, 99, 92, 88, 0, 1),
            O(1, 0, 0, 62, 46, 32, 24, 42, 99, 80, 72, 0, 2),
        }, p => Lfo(p, 33, 28, 5, 3));
    }

    static FilterSettings Flt(string type, double cutoff, double res, double env = 0, int a = 0, int d = 300, double s = 0, int r = 200,
        double key = 0, double vel = 0, double drive = 0, double lfoRate = 0, double lfoDepth = 0) => new()
    {
        Type = type, CutoffHz = cutoff, Resonance = res, EnvAmount = env, AttackMs = a, DecayMs = d, Sustain = s, ReleaseMs = r,
        KeyTrack = key, VelocityAmount = vel, Drive = drive, LfoRateHz = lfoRate, LfoDepth = lfoDepth,
    };

    static UnisonSettings Uni(int voices, double detune, double spread) => new() { Voices = voices, DetuneCents = detune, Spread = spread };

    /// <summary>Analog-style patches: oscillators through the per-voice filter, unison, sub-oscillator, glide.</summary>
    static IEnumerable<Instrument> AnalogSet()
    {
        const string k = "synth";
        yield return Ins("Analog Bass", k, i => { i.Wave = "saw"; i.DecayMs = 300; i.Sustain = 0.8; i.ReleaseMs = 60; i.SubLevel = 0.5;
            i.Filter = Flt("lowpass24", 140, 0.3, 46, 0, 240, 0.15, 100, key: 0.4, vel: 12); });
        yield return Ins("Acid Bass", k, i => { i.Wave = "saw"; i.DecayMs = 200; i.Sustain = 0.7; i.ReleaseMs = 40; i.GlideMs = 60;
            i.Filter = Flt("lowpass24", 180, 0.8, 44, 0, 170, 0, 80, key: 0.3, vel: 18, drive: 0.45); });
        yield return Ins("Juno Pad", k, i => { i.Wave = "pulse"; i.PulseWidth = 50; i.PwmDepth = 32; i.PwmRate = 0.45; i.AttackMs = 380; i.DecayMs = 800; i.Sustain = 0.7; i.ReleaseMs = 900;
            i.SubLevel = 0.25; i.Unison = Uni(2, 7, 0.6); i.Filter = Flt("lowpass", 1500, 0.12, 14, 500, 1500, 0.6, 900, key: 0.3); });
        yield return Ins("Supersaw Lead", k, i => { i.Wave = "supersaw"; i.AttackMs = 5; i.DecayMs = 250; i.Sustain = 0.85; i.ReleaseMs = 160; i.VibratoDepth = 0.15; i.VibratoDelayMs = 300;
            i.Unison = Uni(7, 20, 0.7); i.Filter = Flt("lowpass", 4500, 0.1, 10, 0, 300, 0.5, 200, key: 0.5); });
        yield return Ins("Hoover", k, i => { i.Wave = "supersaw"; i.AttackMs = 10; i.DecayMs = 200; i.Sustain = 0.65; i.ReleaseMs = 180; i.SubLevel = 0.6; i.GlideMs = 110;
            i.Unison = Uni(5, 42, 0.8); i.Filter = Flt("lowpass24", 2600, 0.25, 12, 0, 400, 0.5, 200, drive: 0.5); });
        yield return Ins("Poly Brass", k, i => { i.Wave = "saw"; i.AttackMs = 25; i.DecayMs = 300; i.Sustain = 0.85; i.ReleaseMs = 160;
            i.Unison = Uni(2, 9, 0.4); i.Filter = Flt("lowpass", 420, 0.18, 38, 70, 350, 0.55, 200, key: 0.5, vel: 14); });
        yield return Ins("Sweep Pad", k, i => { i.Wave = "saw"; i.AttackMs = 500; i.ReleaseMs = 1300;
            i.Unison = Uni(3, 14, 0.8); i.Filter = Flt("lowpass24", 260, 0.38, 52, 2600, 3000, 0.55, 1500, key: 0.3); });
        yield return Ins("Filter Pluck", k, i => { i.Wave = "saw"; i.DecayMs = 650; i.Sustain = 0; i.ReleaseMs = 250;
            i.Filter = Flt("lowpass", 320, 0.28, 56, 0, 220, 0, 180, key: 0.6, vel: 16); });
        yield return Ins("Sync Lead", k, i => { i.Wave = "pulse"; i.PulseWidth = 22; i.PwmDepth = 14; i.PwmRate = 3.2; i.DecayMs = 150; i.Sustain = 0.65; i.ReleaseMs = 120; i.VibratoDepth = 0.2; i.VibratoDelayMs = 250;
            i.Unison = Uni(2, 6, 0.3); i.Filter = Flt("lowpass24", 500, 0.62, 34, 0, 420, 0.35, 200, key: 0.7, drive: 0.55); });
        yield return Ins("String Machine", k, i => { i.Wave = "saw"; i.AttackMs = 160; i.ReleaseMs = 480; i.VibratoDepth = 0.1; i.VibratoRate = 5; i.VibratoDelayMs = 300;
            i.Unison = Uni(4, 17, 0.9); i.Filter = Flt("lowpass", 3600, 0.05, key: 0.4); });
        yield return Ins("Sub Bass 2", k, i => { i.Wave = "triangle"; i.AttackMs = 4; i.DecayMs = 80; i.Sustain = 0.65; i.ReleaseMs = 70; i.SubLevel = 0.5; i.GlideMs = 40;
            i.Filter = Flt("lowpass", 300, 0.1, key: 0.5, drive: 0.35); });
        yield return Ins("Resonant Arp", k, i => { i.Wave = "pulse25"; i.DecayMs = 220; i.Sustain = 0.2; i.ReleaseMs = 150;
            i.Filter = Flt("lowpass", 600, 0.7, 32, 0, 130, 0.1, 150, key: 0.5, vel: 12); });
        yield return Ins("Wow Lead", k, i => { i.Wave = "saw"; i.DecayMs = 200; i.Sustain = 0.85; i.ReleaseMs = 120; i.GlideMs = 50;
            i.Unison = Uni(2, 8, 0.3); i.Filter = Flt("lowpass", 800, 0.55, key: 0.6, lfoRate: 4.5, lfoDepth: 18); });
        yield return Ins("Noise Sweep FX", k, i => { i.Wave = "noise"; i.DefaultNote = 72; i.AttackMs = 900; i.ReleaseMs = 700;
            i.Filter = Flt("bandpass", 350, 0.62, 64, 3200, 2000, 0.6, 800); });
        yield return Ins("Analog Bell", k, i => { i.Wave = "pulse12"; i.DecayMs = 1100; i.Sustain = 0; i.ReleaseMs = 800;
            i.Unison = Uni(2, 5, 0.5); i.Filter = Flt("highpass", 900, 0.5, 10, 0, 500, 0, 400, key: 1); });
        yield return Ins("Reese Bass", k, i => { i.Wave = "saw"; i.ReleaseMs = 120; i.SubLevel = 0.4;
            i.Unison = Uni(2, 30, 0.3); i.Filter = Flt("lowpass24", 420, 0.2, key: 0.3, lfoRate: 0.2, lfoDepth: 8); });
        yield return Ins("Trance Pluck", k, i => { i.Wave = "supersaw"; i.DecayMs = 400; i.Sustain = 0.45; i.ReleaseMs = 280;
            i.Unison = Uni(7, 16, 0.8); i.Filter = Flt("lowpass", 1100, 0.22, 44, 0, 230, 0.35, 260, key: 0.5, vel: 12); });
        yield return Ins("Warm Pad", k, i => { i.Wave = "triangle"; i.AttackMs = 320; i.DecayMs = 600; i.Sustain = 0.7; i.ReleaseMs = 900; i.SubLevel = 0.2;
            i.Unison = Uni(3, 10, 0.7); i.Filter = Flt("lowpass", 1400, 0.1, 10, 700, 1000, 1, 900); });
        yield return Ins("Fat Lead", k, i => { i.Wave = "square"; i.Duty = 2; i.DecayMs = 150; i.Sustain = 0.6; i.ReleaseMs = 120; i.SubLevel = 0.4; i.GlideMs = 70; i.VibratoDepth = 0.2; i.VibratoDelayMs = 250;
            i.Unison = Uni(3, 12, 0.5); i.Filter = Flt("lowpass", 2600, 0.3, 14, 0, 300, 0.4, 200, key: 0.5); });
        yield return Ins("Soft Keys", k, i => { i.Wave = "triangle"; i.DecayMs = 900; i.Sustain = 0.25; i.ReleaseMs = 300;
            i.Unison = Uni(2, 5, 0.4); i.Filter = Flt("lowpass", 700, 0.15, 30, 0, 350, 0.1, 250, key: 0.6, vel: 20); });
    }

    static AnalogOsc Osc(string wave, int octave = 0, int semis = 0, double cents = 0, double level = 1, double pw = 50) =>
        new() { Wave = wave, Octave = octave, Semitones = semis, Cents = cents, Level = level, PulseWidth = pw };

    static AnalogPatch Ana(AnalogOsc[] oscs, Action<AnalogPatch>? f = null)
    {
        var p = new AnalogPatch { Oscillators = oscs.ToList() };
        f?.Invoke(p);
        return p;
    }

    /// <summary>Multi-oscillator analog-style patches (instrument.analog): stacked / synced / ring-modulated oscillators.</summary>
    static IEnumerable<Instrument> AnalogPolySet()
    {
        const string k = "synth";
        yield return Ins("Mono Bass", k, i => { i.DecayMs = 320; i.Sustain = 0.75; i.ReleaseMs = 70; i.GlideMs = 40;
            i.Analog = Ana(new[] { Osc("saw"), Osc("saw", cents: 7), Osc("pulse", -1, level: 0.8) }, p => p.Drift = 0.3);
            i.Filter = Flt("lowpass24", 170, 0.28, 42, 0, 260, 0.2, 110, key: 0.4, vel: 12, drive: 0.25); });
        yield return Ins("Pedal Bass", k, i => { i.AttackMs = 6; i.DecayMs = 400; i.Sustain = 0.85; i.ReleaseMs = 140;
            i.Analog = Ana(new[] { Osc("saw", -1, cents: -9), Osc("saw", -1, cents: 9), Osc("triangle", -2, level: 0.7) });
            i.Filter = Flt("lowpass24", 320, 0.15, 18, 0, 500, 0.4, 200, key: 0.3); });
        yield return Ins("Sync Sweep Lead", k, i => { i.DecayMs = 300; i.Sustain = 0.8; i.ReleaseMs = 140; i.VibratoDepth = 0.15; i.VibratoDelayMs = 350;
            i.Analog = Ana(new[] { Osc("saw", level: 0), Osc("saw", semis: 7) }, p => { p.Sync = true; p.PitchEnvAmount = 26; p.PitchEnvDecayMs = 550; p.PitchEnvTarget = "osc2"; });
            i.Filter = Flt("lowpass", 7000, 0.1, key: 0.4); });
        yield return Ins("Sync Bass", k, i => { i.DecayMs = 220; i.Sustain = 0.7; i.ReleaseMs = 60;
            i.Analog = Ana(new[] { Osc("pulse", level: 0.5), Osc("saw", semis: 5) }, p => { p.Sync = true; p.PitchEnvAmount = 19; p.PitchEnvDecayMs = 160; p.PitchEnvTarget = "osc2"; });
            i.Filter = Flt("lowpass24", 900, 0.2, 24, 0, 200, 0.3, 100, key: 0.4, drive: 0.3); });
        yield return Ins("Prophet Brass", k, i => { i.AttackMs = 30; i.DecayMs = 400; i.Sustain = 0.85; i.ReleaseMs = 180;
            i.Analog = Ana(new[] { Osc("saw"), Osc("pulse", cents: 6, pw: 40, level: 0.8) }, p => p.Drift = 0.5);
            i.Filter = Flt("lowpass24", 380, 0.15, 40, 80, 420, 0.55, 220, key: 0.5, vel: 14); });
        yield return Ins("Fifth Lead", k, i => { i.DecayMs = 200; i.Sustain = 0.8; i.ReleaseMs = 120; i.GlideMs = 50; i.VibratoDepth = 0.18; i.VibratoDelayMs = 280;
            i.Analog = Ana(new[] { Osc("saw"), Osc("saw", semis: 7, level: 0.7), Osc("pulse", -1, level: 0.4) });
            i.Filter = Flt("lowpass", 2400, 0.3, 16, 0, 300, 0.4, 200, key: 0.5); });
        yield return Ins("PWM Strings", k, i => { i.AttackMs = 220; i.DecayMs = 600; i.Sustain = 0.85; i.ReleaseMs = 650; i.PwmDepth = 30; i.PwmRate = 0.55;
            i.Analog = Ana(new[] { Osc("pulse"), Osc("pulse", cents: -8, pw: 42), Osc("saw", 1, level: 0.3) }, p => p.Drift = 0.4);
            i.Unison = Uni(2, 6, 0.8); i.Filter = Flt("lowpass", 3200, 0.08, key: 0.4); });
        yield return Ins("Ring Bell", k, i => { i.DecayMs = 1400; i.Sustain = 0; i.ReleaseMs = 900;
            i.Analog = Ana(new[] { Osc("sine", level: 0.5), Osc("sine", 1, 7, level: 0) }, p => p.RingLevel = 1);
            i.Filter = Flt("lowpass", 6000, 0.1, 12, 0, 800, 0, 600, key: 0.5, vel: 14); });
        yield return Ins("Octave Keys", k, i => { i.DecayMs = 700; i.Sustain = 0.25; i.ReleaseMs = 260;
            i.Analog = Ana(new[] { Osc("pulse", pw: 30), Osc("triangle", 1, level: 0.6) });
            i.Filter = Flt("lowpass", 800, 0.2, 34, 0, 320, 0.15, 240, key: 0.6, vel: 18); });
        yield return Ins("Drift Pad", k, i => { i.AttackMs = 450; i.DecayMs = 900; i.Sustain = 0.8; i.ReleaseMs = 1200;
            i.Analog = Ana(new[] { Osc("saw", cents: -9), Osc("saw"), Osc("saw", cents: 9) }, p => p.Drift = 1);
            i.Unison = Uni(2, 5, 0.9); i.Filter = Flt("lowpass24", 700, 0.2, 26, 1200, 2000, 0.6, 1200, key: 0.3); });
        yield return Ins("Wind", k, i => { i.DefaultNote = 72; i.AttackMs = 600; i.ReleaseMs = 900;
            i.Analog = Ana(new[] { Osc("sine", level: 0.05) }, p => p.NoiseLevel = 1);
            i.Filter = Flt("bandpass", 700, 0.6, key: 1, lfoRate: 0.25, lfoDepth: 14); });
        yield return Ins("Organ Stack", k, i => { i.ReleaseMs = 70;
            i.Analog = Ana(new[] { Osc("sine"), Osc("sine", 1, level: 0.6), Osc("sine", 1, 7, level: 0.35) }); });
        yield return Ins("Zap Tom", k, i => { i.DefaultNote = 48; i.DecayMs = 260; i.Sustain = 0; i.ReleaseMs = 120;
            i.Analog = Ana(new[] { Osc("triangle"), Osc("sine", -1, level: 0.6) }, p => { p.PitchEnvAmount = 30; p.PitchEnvDecayMs = 70; }); });
    }

    static Instrument Dm(string name, string type, string style, int note, double tune = 0, double decay = 0.5, double tone = 0.5,
        double snap = 0.5, double drive = 0, int choke = 0) =>
        Ins(name, "synth", i =>
        {
            i.DefaultNote = note;
            i.Drum = new DrumPatch { Type = type, Style = style, Tune = tune, Decay = decay, Tone = tone, Snap = snap, Drive = drive, ChokeGroup = choke };
        });

    /// <summary>Synthesised drum-machine kits (instrument.drum). Default notes follow the General MIDI drum map.</summary>
    static IEnumerable<Instrument> DrumMachineSet()
    {
        yield return Dm("808 Kick", "kick", "808", 36, decay: 0.5, tone: 0.4, snap: 0.4);
        yield return Dm("808 Long Kick", "kick", "808", 36, decay: 0.9, tone: 0.3, snap: 0.3);
        yield return Dm("808 Snare", "snare", "808", 38);
        yield return Dm("808 Clap", "clap", "808", 39);
        yield return Dm("808 Rim", "rim", "808", 37);
        yield return Dm("808 Hat", "hat", "808", 42, snap: 0.2, choke: 1);
        yield return Dm("808 Open Hat", "openhat", "808", 46, snap: 0.2, choke: 1);
        yield return Dm("808 Tom Low", "tom", "808", 41, tune: -5);
        yield return Dm("808 Tom Mid", "tom", "808", 45);
        yield return Dm("808 Tom Hi", "tom", "808", 48, tune: 5);
        yield return Dm("808 Cowbell", "cowbell", "808", 56);
        yield return Dm("808 Clave", "clave", "808", 75);
        yield return Dm("808 Crash", "crash", "808", 49, snap: 0.3);
        yield return Dm("808 Shaker", "shaker", "808", 70);
        yield return Dm("909 Kick", "kick", "909", 36, decay: 0.45, tone: 0.5, snap: 0.5);
        yield return Dm("909 Snare", "snare", "909", 38, snap: 0.6);
        yield return Dm("909 Clap", "clap", "909", 39, decay: 0.55);
        yield return Dm("909 Rim", "rim", "909", 37);
        yield return Dm("909 Hat", "hat", "909", 42, snap: 0.6, choke: 1);
        yield return Dm("909 Open Hat", "openhat", "909", 46, snap: 0.6, choke: 1);
        yield return Dm("909 Tom Low", "tom", "909", 41, tune: -5);
        yield return Dm("909 Tom Mid", "tom", "909", 45);
        yield return Dm("909 Tom Hi", "tom", "909", 48, tune: 5);
        yield return Dm("909 Crash", "crash", "909", 49, snap: 0.7);
        yield return Dm("909 Ride", "ride", "909", 51, snap: 0.5);
    }

    /// <summary>
    /// General MIDI percussion that the kits do not cover: hand percussion, extra cymbals and effects, synthesised with
    /// the drum-machine voice. Each has its General MIDI key as default note, so a MIDI drum part maps onto them directly.
    /// </summary>
    static IEnumerable<Instrument> GmPercussionSet()
    {
        yield return Dm("GM China", "crash", "808", 52, tune: -4, decay: 0.45, snap: 0.6, tone: 0.3);
        yield return Dm("GM Ride Bell", "ride", "909", 53, tune: 5, decay: 0.35, tone: 0.8, snap: 0);
        yield return Dm("GM Tambourine", "tambourine", "808", 54);
        yield return Dm("GM Splash", "crash", "808", 55, tune: 6, decay: 0.2, snap: 0.4);
        yield return Dm("GM Crash 2", "crash", "808", 57, tune: 2, snap: 0.4);
        yield return Dm("GM Vibraslap", "vibraslap", "808", 58);
        yield return Dm("GM Ride 2", "ride", "909", 59, tune: 2, snap: 0.4);
        yield return Dm("GM Bongo Hi", "conga", "808", 60, tune: 12, decay: 0.3, snap: 0.6);
        yield return Dm("GM Bongo Low", "conga", "808", 61, tune: 7, decay: 0.35, snap: 0.5);
        yield return Dm("GM Conga Mute", "conga", "808", 62, tune: 5, decay: 0.15, snap: 0.8);
        yield return Dm("GM Conga Hi", "conga", "808", 63, tune: 4, decay: 0.55, snap: 0.4);
        yield return Dm("GM Conga Low", "conga", "808", 64, tune: -2, decay: 0.65, snap: 0.3);
        yield return Dm("GM Timbale Hi", "timbale", "808", 65, tune: 3);
        yield return Dm("GM Timbale Low", "timbale", "808", 66, tune: -4, decay: 0.6);
        yield return Dm("GM Agogo Hi", "cowbell", "808", 67, tune: 14, decay: 0.45, tone: 0.7);
        yield return Dm("GM Agogo Low", "cowbell", "808", 68, tune: 9, decay: 0.45, tone: 0.7);
        yield return Dm("GM Cabasa", "shaker", "808", 69, decay: 0.7, tone: 0.3, snap: 0.3);
        yield return Dm("GM Maracas", "shaker", "808", 70, decay: 0.35, tone: 0.7, snap: 0.7);
        yield return Dm("GM Whistle Short", "whistle", "808", 71, decay: 0.2);
        yield return Dm("GM Whistle Long", "whistle", "808", 72, tune: -1, decay: 0.85);
        yield return Dm("GM Guiro Short", "guiro", "808", 73, decay: 0.2, snap: 0.7);
        yield return Dm("GM Guiro Long", "guiro", "808", 74, decay: 0.85, snap: 0.4);
        yield return Dm("GM Claves", "clave", "808", 75, decay: 0.6);
        yield return Dm("GM Wood Block Hi", "clave", "808", 76, tune: -14, decay: 0.45, tone: 0.3);
        yield return Dm("GM Wood Block Low", "clave", "808", 77, tune: -19, decay: 0.5, tone: 0.3);
        yield return Dm("GM Cuica Mute", "cuica", "808", 78, tune: 4, decay: 0.3, snap: 0.2);
        yield return Dm("GM Cuica Open", "cuica", "808", 79, decay: 0.7, snap: 0.8);
        yield return Dm("GM Triangle Mute", "triangle", "808", 80, decay: 0.15, choke: 2);
        yield return Dm("GM Triangle Open", "triangle", "808", 81, decay: 0.75, choke: 2);
        yield return Dm("GM Sticks", "clave", "808", 31, tune: -7, decay: 0.2, tone: 0.8);
        yield return Dm("GM Jingle Bell", "tambourine", "808", 83, tune: 5, decay: 0.8, snap: 0.2);
        yield return Dm("GM Bell Tree", "triangle", "808", 84, tune: 7, decay: 0.85);
        yield return Dm("GM Castanets", "clave", "808", 85, tune: -10, decay: 0.3, tone: 0.9);
        yield return Dm("GM Surdo Mute", "tom", "808", 86, tune: -12, decay: 0.3, snap: 0.3);
        yield return Dm("GM Surdo Open", "tom", "808", 87, tune: -12, decay: 0.8, snap: 0.3);
        yield return Dm("GM Pedal Hat", "hat", "808", 44, decay: 0.2, tone: 0.3, snap: 0.3, choke: 1);
    }

    /// <summary>Machine-readable description of the synth features (the "features" block of the catalog).</summary>
    static JsonObject FeaturesJson()
    {
        static JsonArray Arr(IEnumerable<string> items) => new(items.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray());
        var algorithms = new JsonArray();
        for (int a = 1; a <= 32; a++) algorithms.Add(DxVoice.DescribeAlgorithm(a));
        return new JsonObject
        {
            ["note"] = "Everything here is optional; a project that sets none of it renders exactly as before. 'studioOnly' features need a console with synthFeatures=true and are ignored elsewhere; 'anyConsole' features work on every console (not authentic to the hardware).",
            ["studioOnly"] = Arr(new[] { "instrument.filter", "instrument.distortion", "instrument.unison", "instrument.subLevel", "instrument.glideMs", "instrument.dx", "instrument.analog", "instrument.drum", "wave=supersaw", "note.velocity", "note.pan", "automation: cutoff, resonance, pitchBend" }),
            ["anyConsole"] = Arr(new[] { "instrument.envelopeCurve (linear | exponential)", "song.fx (reverb, delay, chorus, compressor, limiter)", "channel.reverbSend / delaySend / chorusSend", "channel.duck", "channel.eq", "automation: volume, pan, reverbSend, delaySend, chorusSend", "song.automation" }),
            ["filter"] = new JsonObject
            {
                ["types"] = Arr(SynthFeatures.FilterTypes),
                ["fields"] = "type, cutoffHz 16..19800, resonance 0..1, envAmount -96..96 semitones, attackMs, decayMs, sustain 0..1, releaseMs, keyTrack 0..1, lfoRateHz 0..50, lfoDepth 0..48 semitones, drive 0..1, velocityAmount -96..96 semitones",
                ["ladder"] = "Moog-style 24 dB/oct: drive saturates inside the resonance loop, resonance thins the bass like the analog circuit; it never self-oscillates",
            },
            ["distortion"] = new JsonObject
            {
                ["types"] = Arr(SynthFeatures.DistortionTypes),
                ["fields"] = "type, amount 0..1 (0 = shaper off), mix 0..1, crushBits 1..16 (0 = off), downsample 1..64 (1 = off). Runs after the filter and before the volume envelope.",
            },
            ["envelopeCurves"] = Arr(SynthFeatures.EnvelopeCurves),
            ["unison"] = "voices 1..7, detuneCents 0..100, spread 0..1; waves pulse / square / pulse25 / pulse12 / saw / triangle / sine / supersaw (supersaw without a unison block = 7 voices, 18 cents, spread 0.6)",
            ["dx"] = new JsonObject
            {
                ["patch"] = "algorithm 1..32, feedback 0..7, oscKeySync, transpose 0..48 (24 = none), pitchRates[4], pitchLevels[4] (50 = no change), lfoSpeed, lfoDelay, lfoPmd, lfoAmd 0..99, lfoSync, lfoWave 0..5 (triangle, saw down, saw up, square, sine, sample&hold), pitchModSens 0..7, operators[6] = OP1..OP6",
                ["operator"] = "rates[4] R1..R4 0..99, levels[4] L1..L4 0..99, outputLevel 0..99, mode 0 ratio / 1 fixed, coarse 0..31, fine 0..99, detune -7..7, velocitySens 0..7, rateScaling 0..7, ampModSens 0..3, breakPoint 0..99 (39 = C3 = MIDI 60), leftDepth, rightDepth 0..99, leftCurve, rightCurve 0..3 (-LIN, -EXP, +EXP, +LIN)",
                ["algorithms"] = algorithms,
            },
            ["analog"] = new JsonObject
            {
                ["patch"] = "oscillators[1..3], sync (osc 2 hard-synced to osc 1), ringLevel 0..1 (osc1 x osc2), noiseLevel 0..1, pitchEnvAmount -48..48 semitones, pitchEnvDecayMs 1..10000, pitchEnvTarget, drift 0..1. Uses the instrument's filter, ADSR, unison, glideMs, vibrato and pwmDepth / pwmRate.",
                ["oscillator"] = "wave, octave -4..4, semitones -24..24, cents -100..100, level 0..1, pulseWidth 5..95 percent",
                ["waves"] = Arr(SynthFeatures.AnalogWaves),
                ["pitchEnvTargets"] = Arr(SynthFeatures.PitchEnvTargets),
            },
            ["drum"] = new JsonObject
            {
                ["patch"] = "type, style, tune -24..24 semitones, decay 0..1, tone 0..1, snap 0..1, drive 0..1, chokeGroup 0..16 (same group on one track cut each other: closed hat chokes open hat). One-shot: note length is ignored, note volume is the accent, a note above / below defaultNote re-tunes the drum.",
                ["types"] = Arr(SynthFeatures.DrumTypes),
                ["styles"] = Arr(SynthFeatures.DrumStyles),
                ["kits"] = Arr(new[] { "808", "909" }),
            },
            ["fx"] = new JsonObject
            {
                ["reverb"] = "enabled, size 0..1, decaySeconds 0.1..20, damping 0..1, preDelayMs 0..250, lowCutHz, level 0..2",
                ["delay"] = "enabled, timeSteps (fractional steps; used when timeMs is 0), timeMs 1..4000, feedback 0..0.95, pingPong, lowCutHz, highCutHz, level 0..2",
                ["chorus"] = "enabled, rateHz 0.01..10, depthMs 0..10, voices 1..4, level 0..2",
                ["compressor"] = "enabled, thresholdDb -60..0, ratio 1..20, attackMs, releaseMs, makeupDb -12..24",
                ["limiter"] = "enabled, ceilingDb -12..0, releaseMs 10..2000 (look-ahead brick-wall limiter; replaces the tanh soft clipper)",
            },
            ["channel"] = new JsonObject
            {
                ["sends"] = Arr(new[] { "reverbSend", "delaySend", "chorusSend" }),
                ["duck"] = "source (channel index), depth 0..1, attackMs, releaseMs",
                ["eq"] = "lowCutHz, highCutHz, lowShelfDb, highShelfDb (-24..24), lowShelfHz, highShelfHz",
            },
            ["automation"] = new JsonObject
            {
                ["lane"] = "{param, curve, points:[{step, value}]}; before the first point the first value holds, after the last point the last value",
                ["curves"] = Arr(AutomationLane.Curves),
                ["channelParams"] = new JsonObject
                {
                    ["volume"] = "absolute 0..2, replaces channel.volume",
                    ["pan"] = "absolute -1..1 (stereo consoles without fixed pan)",
                    ["cutoff"] = "semitones added to the instrument filter cutoff, -96..96 (studio only)",
                    ["resonance"] = "absolute 0..1, replaces filter.resonance (studio only)",
                    ["pitchBend"] = "semitones -48..48 (studio only)",
                    ["reverbSend"] = "absolute 0..1",
                    ["delaySend"] = "absolute 0..1",
                    ["chorusSend"] = "absolute 0..1",
                },
                ["songParams"] = new JsonObject
                {
                    ["master.volume"] = "0..2 (before compressor / limiter)",
                    ["fx.reverb.level"] = "0..2",
                    ["fx.delay.level"] = "0..2",
                    ["fx.delay.feedback"] = "0..0.95",
                    ["fx.chorus.level"] = "0..2",
                },
            },
            ["noteFields"] = "velocity 0..127 (null = volume/15*127; drives filter.velocityAmount and DX velocitySens, not the loudness), pan -1..1 (offset to the track pan)",
            ["examples"] = Arr(new[] { "studio", ExampleSongs.ShowcaseId }),
        };
    }
}
