using ChipTuneStudio.Core;

namespace ChipTuneStudio.Cli;

// Checks of the ladder filter, the distortion stage and the exponential volume envelope.
static partial class SelfTest
{
    static Instrument Voice(string wave, Action<Instrument>? f = null)
    {
        var i = new Instrument { Name = "probe", For = "synth", Wave = wave };
        f?.Invoke(i);
        return i;
    }

    static float[] Note1(Instrument ins, int pitch = 45, int length = 16) => Mono(Custom(ins, (0, length, pitch)), 1);

    static bool Finite(float[] x, double limit) => x.All(v => float.IsFinite(v) && Math.Abs(v) < limit);

    static void Shaping()
    {
        const double sr = Renderer.SampleRate;

        // ---- ladder filter: saw at A2 (110 Hz)
        var open = Note1(Voice("saw"));
        var lp12 = Note1(Voice("saw", i => i.Filter = new FilterSettings { Type = "lowpass", CutoffHz = 500, Resonance = 0 }));
        var ladder = Note1(Voice("saw", i => i.Filter = new FilterSettings { Type = "ladder", CutoffHz = 500, Resonance = 0 }));
        double fund = PowerAt(ladder, 110, 0.3, 1.5) / PowerAt(open, 110, 0.3, 1.5);
        double high = PowerAt(ladder, 3080, 0.3, 1.5) / PowerAt(open, 3080, 0.3, 1.5);
        Check(fund > 0.3 && high < 1e-3, F($"ladder: passes the fundamental ({fund:0.00}) and cuts 3 kHz ({high:0.0e0})"));
        Check(PowerAt(ladder, 3080, 0.3, 1.5) < 0.2 * PowerAt(lp12, 3080, 0.3, 1.5), "ladder: 24 dB/oct is steeper than the 12 dB lowpass");

        var res0 = Note1(Voice("saw", i => i.Filter = new FilterSettings { Type = "ladder", CutoffHz = 770, Resonance = 0 }));
        var res9 = Note1(Voice("saw", i => i.Filter = new FilterSettings { Type = "ladder", CutoffHz = 770, Resonance = 0.95 }));
        double peak = PowerAt(res9, 770, 0.3, 1.5) / PowerAt(res0, 770, 0.3, 1.5);
        Check(peak > 4 && Finite(res9, 4), F($"ladder: resonance boosts the cutoff region ({peak:0.0}x) and stays stable"));

        var dry = Note1(Voice("saw", i => i.Filter = new FilterSettings { Type = "ladder", CutoffHz = 1200, Resonance = 0.6 }));
        var driven = Note1(Voice("saw", i => i.Filter = new FilterSettings { Type = "ladder", CutoffHz = 1200, Resonance = 0.6, Drive = 1 }));
        Check(!dry.AsSpan().SequenceEqual(driven) && Finite(driven, 4), "ladder: drive saturates inside the loop");

        // ---- distortion: sine at A4 (440 Hz)
        var clean = Note1(Voice("sine"), 69);
        var soft = Note1(Voice("sine", i => i.Distortion = new DistortionSettings { Type = "soft", Amount = 0.8 }), 69);
        double h3Clean = PowerAt(clean, 1320, 0.3, 1.5), h3Soft = PowerAt(soft, 1320, 0.3, 1.5);
        Check(h3Soft > 1000 * Math.Max(h3Clean, 1e-12), "distortion: soft clipping adds odd harmonics to a sine");
        var asym = Note1(Voice("sine", i => i.Distortion = new DistortionSettings { Type = "asym", Amount = 0.8 }), 69);
        Check(PowerAt(asym, 880, 0.3, 1.5) > 1000 * Math.Max(PowerAt(soft, 880, 0.3, 1.5), 1e-12), "distortion: asym adds even harmonics, soft does not");

        foreach (var type in SynthFeatures.DistortionTypes)
        {
            var y = Note1(Voice("saw", i => i.Distortion = new DistortionSettings { Type = type, Amount = 1 }), 57);
            double rms = Rms(y, 0.3, 1.5);
            Check(Finite(y, 2) && rms > 0.02, F($"distortion: type {type} is audible and bounded (rms {rms:0.000})"));
        }

        var bypass = Note1(Voice("sine", i => i.Distortion = new DistortionSettings { Amount = 0 }), 69);
        var mix0 = Note1(Voice("sine", i => i.Distortion = new DistortionSettings { Type = "fold", Amount = 1, Mix = 0, CrushBits = 3 }), 69);
        var plainX = Note1(Voice("sine", i => i.GlideMs = 1), 69); // same synth-feature path, no distortion
        Check(bypass.AsSpan().SequenceEqual(plainX) && mix0.AsSpan().SequenceEqual(plainX), "distortion: amount 0 / mix 0 pass the signal through unchanged");

        var crushed = Note1(Voice("sine", i => i.Distortion = new DistortionSettings { Amount = 0, CrushBits = 2 }), 69);
        double h3Crush = PowerAt(crushed, 1320, 0.3, 1.5);
        Check(h3Crush > 50 * Math.Max(h3Clean, 1e-12), F($"distortion: the bit crusher adds harmonics ({h3Crush:0.0e0} vs clean {h3Clean:0.0e0}, fundamental {PowerAt(crushed, 440, 0.3, 1.5):0.0e0})"));
        double alias = sr / 8 - 440;
        var down = Note1(Voice("sine", i => i.Distortion = new DistortionSettings { Amount = 0, Downsample = 8 }), 69);
        Check(PowerAt(down, alias, 0.3, 1.5) > 1000 * Math.Max(PowerAt(clean, alias, 0.3, 1.5), 1e-12), F($"distortion: downsample 8 folds an alias to {alias:0} Hz"));

        var hostile = Note1(Voice("saw", i => i.Distortion = new DistortionSettings { Type = "nonsense", Amount = double.NaN, Mix = double.PositiveInfinity, CrushBits = -5, Downsample = 1000 }));
        Check(Finite(hostile, 2), "distortion: hostile values render without NaN or blow-ups");

        // ---- exponential envelope: sine at A4, 500 ms decay to sustain 0, then a 500 ms release
        Instrument Env(string? curve, int atk = 0, int dec = 500, double sus = 0, int rel = 0) =>
            Voice("sine", i => { i.AttackMs = atk; i.DecayMs = dec; i.Sustain = sus; i.ReleaseMs = rel; i.EnvelopeCurve = curve; });
        var lin = Note1(Env(null), 69);
        var linNamed = Note1(Env("linear"), 69);
        var exp = Note1(Env("exponential"), 69);
        Check(lin.AsSpan().SequenceEqual(linNamed), "envelope: \"linear\" renders exactly like the default");
        double lin1 = Rms(lin, 0.2, 0.3), exp1 = Rms(exp, 0.2, 0.3);
        // a true exponential loses the same share every 100 ms: e^(6.9 * 0.1 / 0.5) = about 4x
        double step = Rms(exp, 0.05, 0.1) / Rms(exp, 0.15, 0.2);
        Check(exp1 < 0.5 * lin1 && step is > 3 and < 5.5, F($"envelope: exponential decay falls by a constant ratio ({step:0.0}x per 100 ms; {exp1:0.000} vs {lin1:0.000} at 250 ms)"));
        Check(Rms(exp, 0.55, 0.9) < 1e-4, "envelope: exponential decay reaches silence at decayMs");

        var linA = Note1(Env(null, atk: 400, dec: 0, sus: 1), 69);
        var expA = Note1(Env("exponential", atk: 400, dec: 0, sus: 1), 69);
        Check(Rms(expA, 0.08, 0.12) > 1.5 * Rms(linA, 0.08, 0.12) && Math.Abs(Rms(expA, 0.6, 0.9) / Rms(linA, 0.6, 0.9) - 1) < 0.02,
            "envelope: exponential attack rises faster and arrives at the same level");

        // release: note of 4 steps (0.5 s) at sustain 1, 400 ms release
        var linR = Mono(Custom(Env(null, dec: 0, sus: 1, rel: 400), (0, 4, 69)), 1);
        var expR = Mono(Custom(Env("exponential", dec: 0, sus: 1, rel: 400), (0, 4, 69)), 1);
        Check(Rms(expR, 0.6, 0.7) < 0.6 * Rms(linR, 0.6, 0.7) && Rms(expR, 0.95, 1.2) < 1e-4, "envelope: exponential release fades naturally and ends");

        // the curve also works on an authentic console (software envelope of the sound driver)
        var nes = Consoles.Get("nes");
        Song NesSong(string? curve)
        {
            var s = nes.CreateSong("t");
            s.EchoEnabled = false; s.LengthSteps = 16;
            var ins = s.FindInstrument(s.Channels[0].Instrument)!;
            ins.AttackMs = 0; ins.DecayMs = 600; ins.Sustain = 0; ins.EnvelopeCurve = curve;
            s.Channels[0].Notes.Add(new Note { Step = 0, Length = 16, Pitch = 69, Volume = 15 });
            return s;
        }
        var nesLin = Renderer.Render(NesSong(null), nes, 0, -1, 0);
        var nesExp = Renderer.Render(NesSong("exponential"), nes, 0, -1, 0);
        Check(!nesLin.AsSpan().SequenceEqual(nesExp), "envelope: envelopeCurve works on the classic consoles too");
    }
}
