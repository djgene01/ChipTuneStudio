using System.Text.Json.Serialization;

namespace ChipTuneStudio.Core;

// Data model of the synth features: per-voice filter, unison, DX7-style FM, send effects, sidechain and automation.
// Everything here is optional: a project that sets none of it renders exactly as it always did.

/// <summary>
/// Per-voice filter of a studio-console instrument (state-variable, zero-delay feedback). The cutoff is
/// cutoffHz shifted (in semitones) by its own ADSR envelope, key tracking, an LFO, key velocity and the track's
/// "cutoff" automation lane. Ignored on the authentic consoles.
/// </summary>
public sealed class FilterSettings
{
    /// <summary>"lowpass" (12 dB/oct), "lowpass24" (24 dB/oct), "ladder" (Moog-style 24 dB/oct with drive inside the
    /// resonance loop), "highpass", "bandpass" or "notch".</summary>
    public string Type { get; set; } = "lowpass";
    /// <summary>Base cutoff frequency in Hz (16..19800).</summary>
    public double CutoffHz { get; set; } = 2000;
    /// <summary>Resonance 0..1 (0 = flat, 1 = a strong, still stable peak).</summary>
    public double Resonance { get; set; } = 0.2;
    /// <summary>Envelope amount in semitones (-96..96): how far the filter envelope moves the cutoff at its peak.</summary>
    public double EnvAmount { get; set; }
    /// <summary>Filter envelope attack in ms.</summary>
    public int AttackMs { get; set; }
    /// <summary>Filter envelope decay in ms.</summary>
    public int DecayMs { get; set; } = 300;
    /// <summary>Filter envelope sustain level 0..1.</summary>
    public double Sustain { get; set; }
    /// <summary>Filter envelope release in ms.</summary>
    public int ReleaseMs { get; set; } = 200;
    /// <summary>Key tracking 0..1: 1 = the cutoff follows the note pitch exactly (reference note C4 = 60).</summary>
    public double KeyTrack { get; set; }
    /// <summary>Cutoff LFO rate in Hz (0 = off). The LFO restarts on every note.</summary>
    public double LfoRateHz { get; set; }
    /// <summary>Cutoff LFO depth in semitones (0..48).</summary>
    public double LfoDepth { get; set; }
    /// <summary>Pre-filter soft saturation 0..1.</summary>
    public double Drive { get; set; }
    /// <summary>Velocity to cutoff in semitones (-96..96) at velocity 127 (scaled linearly below).</summary>
    public double VelocityAmount { get; set; }
}

/// <summary>
/// Per-voice distortion / lo-fi stage of a studio-console instrument, after the filter: a waveshaper, then a
/// bit crusher and a sample-rate reducer. Ignored on the authentic consoles.
/// </summary>
public sealed class DistortionSettings
{
    /// <summary>"soft" (tanh), "hard" (clip), "cubic", "diode", "asym" (biased tanh, adds even harmonics), "tube"
    /// (asymmetric triode-style), "fold" (triangle wavefolder), "sinefold" or "shape" (classic x/(1+k|x|)).</summary>
    public string Type { get; set; } = "soft";
    /// <summary>Drive 0..1 (0 = the shaper is off; crush / downsample still apply).</summary>
    public double Amount { get; set; } = 0.5;
    /// <summary>Wet / dry mix 0..1 of the whole stage.</summary>
    public double Mix { get; set; } = 1;
    /// <summary>Bit crusher: bits of resolution 1..16, 0 = off.</summary>
    public int CrushBits { get; set; }
    /// <summary>Sample-rate reducer: hold every Nth sample, 1..64 (1 = off).</summary>
    public int Downsample { get; set; } = 1;
}

/// <summary>Stacked detuned oscillators (studio console; pulse / saw / triangle / sine / supersaw waves).</summary>
public sealed class UnisonSettings
{
    /// <summary>Number of oscillators 1..7.</summary>
    public int Voices { get; set; } = 1;
    /// <summary>Detune of the outermost oscillators in cents (0..100); the others are spread in between.</summary>
    public double DetuneCents { get; set; } = 12;
    /// <summary>Stereo spread 0..1 (0 = mono; low-detuned oscillators left, high-detuned right).</summary>
    public double Spread { get; set; } = 0.5;
}

/// <summary>One DX7 operator. Parameter names and ranges follow the DX7 voice data.</summary>
public sealed class DxOperator
{
    /// <summary>EG rates R1..R4, each 0..99 (99 = fastest). R4 is the release rate.</summary>
    public int[] Rates { get; set; } = { 99, 99, 99, 99 };
    /// <summary>EG levels L1..L4, each 0..99. L3 is the sustain level, L4 the level after release (normally 0).</summary>
    public int[] Levels { get; set; } = { 99, 99, 99, 0 };
    /// <summary>Output level 0..99 (about 0.75 dB per step): loudness of a carrier, modulation depth of a modulator.</summary>
    public int OutputLevel { get; set; }
    /// <summary>Oscillator mode: 0 = frequency ratio, 1 = fixed frequency.</summary>
    public int Mode { get; set; }
    /// <summary>Coarse 0..31. Ratio mode: 0 = 0.5, otherwise the ratio. Fixed mode: 0..3 = 1 / 10 / 100 / 1000 Hz.</summary>
    public int Coarse { get; set; } = 1;
    /// <summary>Fine 0..99. Ratio mode: ratio * (1 + fine/100). Fixed mode: Hz * 10^(fine/100).</summary>
    public int Fine { get; set; }
    /// <summary>Detune -7..7 (about one cent per step).</summary>
    public int Detune { get; set; }
    /// <summary>Key velocity sensitivity 0..7.</summary>
    public int VelocitySens { get; set; }
    /// <summary>Keyboard rate scaling 0..7 (higher notes get faster envelopes).</summary>
    public int RateScaling { get; set; }
    /// <summary>Amplitude modulation sensitivity 0..3 (how much the LFO's AMD affects this operator).</summary>
    public int AmpModSens { get; set; }
    /// <summary>Keyboard level scaling break point 0..99 (0 = A-1 = MIDI 21, 39 = C3 = MIDI 60).</summary>
    public int BreakPoint { get; set; } = 39;
    /// <summary>Level scaling depth 0..99 below the break point.</summary>
    public int LeftDepth { get; set; }
    /// <summary>Level scaling depth 0..99 above the break point.</summary>
    public int RightDepth { get; set; }
    /// <summary>Left curve 0..3: 0 = -LIN, 1 = -EXP, 2 = +EXP, 3 = +LIN.</summary>
    public int LeftCurve { get; set; }
    /// <summary>Right curve 0..3: 0 = -LIN, 1 = -EXP, 2 = +EXP, 3 = +LIN.</summary>
    public int RightCurve { get; set; }
}

/// <summary>
/// Yamaha DX7 style voice: six sine operators combined by one of the 32 DX7 algorithms.
/// operators[0] is OP1 ... operators[5] is OP6 (missing operators are silent).
/// </summary>
public sealed class DxPatch
{
    /// <summary>Algorithm 1..32 (the DX7 routing chart).</summary>
    public int Algorithm { get; set; } = 1;
    /// <summary>Feedback 0..7 of the algorithm's feedback loop.</summary>
    public int Feedback { get; set; }
    /// <summary>Oscillator key sync: restart every operator's phase on each note.</summary>
    public bool OscKeySync { get; set; } = true;
    /// <summary>Transpose 0..48 in semitones, 24 = no transposition.</summary>
    public int Transpose { get; set; } = 24;
    /// <summary>Pitch EG rates PR1..PR4 (0..99).</summary>
    public int[] PitchRates { get; set; } = { 99, 99, 99, 99 };
    /// <summary>Pitch EG levels PL1..PL4 (0..99, 50 = no pitch change, range about +/-4 octaves).</summary>
    public int[] PitchLevels { get; set; } = { 50, 50, 50, 50 };
    /// <summary>LFO speed 0..99 (35 is about 6 Hz).</summary>
    public int LfoSpeed { get; set; } = 35;
    /// <summary>LFO delay 0..99 before the modulation fades in.</summary>
    public int LfoDelay { get; set; }
    /// <summary>LFO pitch modulation depth 0..99 (vibrato; scaled by pitchModSens).</summary>
    public int LfoPmd { get; set; }
    /// <summary>LFO amplitude modulation depth 0..99 (tremolo / wah; scaled by each operator's ampModSens).</summary>
    public int LfoAmd { get; set; }
    /// <summary>LFO key sync: restart the LFO on each note.</summary>
    public bool LfoSync { get; set; } = true;
    /// <summary>LFO wave 0..5: triangle, saw down, saw up, square, sine, sample and hold.</summary>
    public int LfoWave { get; set; }
    /// <summary>Pitch modulation sensitivity 0..7.</summary>
    public int PitchModSens { get; set; } = 3;
    /// <summary>OP1..OP6.</summary>
    public List<DxOperator> Operators { get; set; } = new();
}

/// <summary>Sidechain ducking of a channel by another channel's level.</summary>
public sealed class DuckSettings
{
    /// <summary>Index of the channel that triggers the ducking (e.g. the kick track). Its pre-fader signal is used, so a
    /// source with volume 0 still triggers (a "ghost kick"); a muted source does not.</summary>
    public int Source { get; set; }
    /// <summary>Gain reduction 0..1 at full source level (0.6 = dips to 40 %).</summary>
    public double Depth { get; set; } = 0.6;
    /// <summary>How fast the gain dips, in ms.</summary>
    public double AttackMs { get; set; } = 5;
    /// <summary>How fast the gain recovers, in ms.</summary>
    public double ReleaseMs { get; set; } = 180;
}

/// <summary>Channel equaliser. A value of 0 switches that band off.</summary>
public sealed class ChannelEq
{
    /// <summary>High-pass (12 dB/oct) corner in Hz, 0 = off.</summary>
    public double LowCutHz { get; set; }
    /// <summary>Low-pass (12 dB/oct) corner in Hz, 0 = off.</summary>
    public double HighCutHz { get; set; }
    /// <summary>Low shelf gain in dB (-24..24).</summary>
    public double LowShelfDb { get; set; }
    /// <summary>High shelf gain in dB (-24..24).</summary>
    public double HighShelfDb { get; set; }
    /// <summary>Low shelf corner in Hz.</summary>
    public double LowShelfHz { get; set; } = 200;
    /// <summary>High shelf corner in Hz.</summary>
    public double HighShelfHz { get; set; } = 4000;
}

public sealed class AutomationPoint
{
    /// <summary>Position in steps from the song start (fractions allowed).</summary>
    public double Step { get; set; }
    public double Value { get; set; }
}

/// <summary>
/// One automated parameter. Before the first point the first value applies, after the last point the last value.
/// Channel params: volume (absolute 0..2, replaces channel.volume), pan (-1..1), cutoff (semitones added to the
/// instrument filter cutoff, -96..96), resonance (absolute 0..1), pitchBend (semitones -48..48), reverbSend, delaySend,
/// chorusSend (absolute 0..1). Song params: master.volume (0..2), fx.reverb.level, fx.delay.level, fx.delay.feedback,
/// fx.chorus.level.
/// </summary>
public sealed class AutomationLane
{
    public string Param { get; set; } = "";
    /// <summary>"linear" (default), "step" (hold each value until the next point) or "smooth" (ease in/out).</summary>
    public string Curve { get; set; } = "linear";
    public List<AutomationPoint> Points { get; set; } = new();

    public static readonly string[] ChannelParams = { "volume", "pan", "cutoff", "resonance", "pitchBend", "reverbSend", "delaySend", "chorusSend" };
    public static readonly string[] SongParams = { "master.volume", "fx.reverb.level", "fx.delay.level", "fx.delay.feedback", "fx.chorus.level" };
    public static readonly string[] Curves = { "linear", "step", "smooth" };

    /// <summary>Value at a (fractional) step, or null if the lane has no points.</summary>
    public double? ValueAt(double step)
    {
        var pts = Points;
        if (pts == null || pts.Count == 0) return null;
        // points are normally sorted; tolerate unsorted input by scanning for the neighbours
        AutomationPoint? before = null, after = null;
        foreach (var p in pts)
        {
            if (p == null) continue;
            if (p.Step <= step) { if (before == null || p.Step >= before.Step) before = p; }
            else if (after == null || p.Step < after.Step) after = p;
        }
        if (before == null) return after?.Value;
        if (after == null) return before.Value;
        double span = after.Step - before.Step;
        if (!(span > 0)) return after.Value;
        double t = (step - before.Step) / span;
        if (string.Equals(Curve, "step", StringComparison.OrdinalIgnoreCase)) return before.Value;
        if (string.Equals(Curve, "smooth", StringComparison.OrdinalIgnoreCase)) t = t * t * (3 - 2 * t);
        return before.Value + (after.Value - before.Value) * t;
    }
}

/// <summary>Algorithmic stereo reverb (8-line feedback delay network), fed by the channels' reverbSend.</summary>
public sealed class ReverbSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Room size 0..1.</summary>
    public double Size { get; set; } = 0.6;
    /// <summary>Decay time (RT60) in seconds, 0.1..20.</summary>
    public double DecaySeconds { get; set; } = 2.2;
    /// <summary>High-frequency damping 0..1.</summary>
    public double Damping { get; set; } = 0.5;
    /// <summary>Pre-delay in ms, 0..250.</summary>
    public double PreDelayMs { get; set; } = 15;
    /// <summary>High-pass on the reverb input in Hz (keeps bass out of the tail), 0 = off.</summary>
    public double LowCutHz { get; set; } = 150;
    /// <summary>Return level 0..2.</summary>
    public double Level { get; set; } = 0.5;
}

/// <summary>Stereo feedback delay, fed by the channels' delaySend.</summary>
public sealed class DelaySettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Delay time in steps (fractions allowed; 3 = dotted eighth at 4 steps per beat). Used when timeMs is 0.</summary>
    public double TimeSteps { get; set; } = 3;
    /// <summary>Delay time in ms (1..4000); 0 = use timeSteps.</summary>
    public double TimeMs { get; set; }
    /// <summary>Feedback 0..0.95.</summary>
    public double Feedback { get; set; } = 0.4;
    /// <summary>Ping-pong: repeats alternate left / right.</summary>
    public bool PingPong { get; set; } = true;
    /// <summary>High-pass in the feedback path in Hz, 0 = off.</summary>
    public double LowCutHz { get; set; } = 200;
    /// <summary>Low-pass in the feedback path in Hz, 0 = off.</summary>
    public double HighCutHz { get; set; } = 6000;
    /// <summary>Return level 0..2.</summary>
    public double Level { get; set; } = 0.6;
}

/// <summary>Stereo chorus, fed by the channels' chorusSend (the dry signal stays in the mix).</summary>
public sealed class ChorusSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Modulation rate in Hz, 0.01..10.</summary>
    public double RateHz { get; set; } = 0.6;
    /// <summary>Modulation depth in ms, 0..10.</summary>
    public double DepthMs { get; set; } = 3;
    /// <summary>Delay taps per side, 1..4.</summary>
    public int Voices { get; set; } = 2;
    /// <summary>Return level 0..2.</summary>
    public double Level { get; set; } = 0.7;
}

/// <summary>Stereo-linked master bus compressor ("glue").</summary>
public sealed class CompressorSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Threshold in dBFS, -60..0.</summary>
    public double ThresholdDb { get; set; } = -14;
    /// <summary>Ratio 1..20.</summary>
    public double Ratio { get; set; } = 3;
    public double AttackMs { get; set; } = 15;
    public double ReleaseMs { get; set; } = 180;
    /// <summary>Make-up gain in dB, -12..24.</summary>
    public double MakeupDb { get; set; }
}

/// <summary>Look-ahead brick-wall limiter. When enabled it REPLACES the output soft clipper (tanh) for this song.</summary>
public sealed class LimiterSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Output ceiling in dBFS, -12..0.</summary>
    public double CeilingDb { get; set; } = -0.3;
    /// <summary>Gain recovery time in ms, 10..2000.</summary>
    public double ReleaseMs { get; set; } = 120;
}

/// <summary>Song effects: send effects (reverb, delay, chorus) and master dynamics (compressor, limiter).</summary>
public sealed class SongFx
{
    public ReverbSettings? Reverb { get; set; }
    public DelaySettings? Delay { get; set; }
    public ChorusSettings? Chorus { get; set; }
    public CompressorSettings? Compressor { get; set; }
    public LimiterSettings? Limiter { get; set; }
}

public static partial class SynthFeatures
{
    public static readonly string[] FilterTypes = { "lowpass", "lowpass24", "ladder", "highpass", "bandpass", "notch" };
    public static readonly string[] DistortionTypes = { "soft", "hard", "cubic", "diode", "asym", "tube", "fold", "sinefold", "shape" };
    public static readonly string[] EnvelopeCurves = { "linear", "exponential" };

    /// <summary>Finite and clamped (non-finite values become <paramref name="def"/>).</summary>
    internal static double C(double v, double lo, double hi, double def) => double.IsFinite(v) ? Math.Clamp(v, lo, hi) : def;
    internal static double C(double v, double lo, double hi) => double.IsFinite(v) ? Math.Clamp(v, lo, hi) : lo;
    internal static int At(int[]? a, int i, int def, int lo = 0, int hi = 99) => a != null && i < a.Length ? Math.Clamp(a[i], lo, hi) : def;

    /// <summary>
    /// Non-fatal problems of a project's synth features (things the renderer silently ignores or clamps): unknown
    /// automation params / curves / filter types, a duck source that does not exist, DX patches without an audible
    /// carrier, and synth features used on a console that has none. Empty list = nothing to report.
    /// </summary>
    public static List<string> FindWarnings(Song s, ConsoleTemplate? con = null)
    {
        var w = new List<string>();
        con ??= s.ConsoleId == null ? null : Consoles.Find(s.ConsoleId);
        bool synth = con?.SupportsSynthFeatures ?? true;
        string conName = con?.Id ?? "this console";
        if (s.Instruments != null)
            foreach (var ins in s.Instruments)
            {
                if (ins == null) continue;
                string who = $"instrument {ins.Id} ('{ins.Name}')";
                if (!synth && (ins.Filter != null || ins.Distortion != null || ins.Unison != null || ins.Dx != null || ins.Analog != null || ins.Drum != null || ins.SubLevel != 0 || ins.GlideMs != 0))
                    w.Add($"{who}: filter / distortion / unison / subLevel / glideMs / dx / analog / drum are ignored on console '{conName}' (studio console only)");
                if (ins.Distortion is { } dist && !DistortionTypes.Contains((dist.Type ?? "").ToLowerInvariant()))
                    w.Add($"{who}: unknown distortion type '{dist.Type}' (using soft); valid: {string.Join(", ", DistortionTypes)}");
                if (ins.EnvelopeCurve != null && !EnvelopeCurves.Contains(ins.EnvelopeCurve.ToLowerInvariant()))
                    w.Add($"{who}: unknown envelopeCurve '{ins.EnvelopeCurve}' (using linear); valid: {string.Join(", ", EnvelopeCurves)}");
                AnalogDrumWarnings(ins, who, w);
                if (ins.Sample is { } smp)
                {
                    if (smp.Problem() is { } sprob) w.Add($"{who}: {sprob}");
                    if (con != null && !con.Channels.Any(c => SampleData.KindPlays(c.Kind)))
                        w.Add($"{who}: sample is ignored on console '{conName}' (it has no sample channel; samples play on studio, snes, amiga, x68000 ADPCM and NES DPCM)");
                    else if (ins.Dx != null || ins.Drum != null || ins.Analog is { Oscillators.Count: > 0 })
                        w.Add($"{who}: sample is ignored because the instrument also has a {(ins.Dx != null ? "dx" : ins.Drum != null ? "drum" : "analog")} patch");
                }
                if (ins.Filter is { } f && !FilterTypes.Contains((f.Type ?? "").ToLowerInvariant()))
                    w.Add($"{who}: unknown filter type '{f.Type}' (using lowpass); valid: {string.Join(", ", FilterTypes)}");
                if (ins.Dx is { } dx)
                {
                    if (dx.Algorithm < 1 || dx.Algorithm > 32) w.Add($"{who}: dx.algorithm {dx.Algorithm} is outside 1..32 (clamped)");
                    if (dx.Operators == null || dx.Operators.Count != 6) w.Add($"{who}: dx.operators should have exactly 6 entries (OP1..OP6); missing ones are silent, extra ones ignored");
                    else if (!DxVoice.HasAudibleCarrier(dx)) w.Add($"{who}: no carrier operator of dx algorithm {dx.Algorithm} has an outputLevel above 0 - the patch is silent");
                }
            }
        void Lanes(List<AutomationLane>? lanes, string where, string[] valid, bool channel)
        {
            if (lanes == null) return;
            foreach (var l in lanes)
            {
                if (l == null) continue;
                if (!valid.Contains(l.Param, StringComparer.OrdinalIgnoreCase))
                    w.Add($"{where}: unknown automation param '{l.Param}' (ignored); valid: {string.Join(", ", valid)}");
                else if (channel && !synth && (Is(l.Param, "cutoff") || Is(l.Param, "resonance") || Is(l.Param, "pitchBend")))
                    w.Add($"{where}: automation param '{l.Param}' is ignored on console '{conName}' (studio console only)");
                if (!AutomationLane.Curves.Contains(l.Curve ?? "", StringComparer.OrdinalIgnoreCase))
                    w.Add($"{where}: unknown automation curve '{l.Curve}' (using linear); valid: {string.Join(", ", AutomationLane.Curves)}");
                if (l.Points == null || l.Points.Count == 0) w.Add($"{where}: automation lane '{l.Param}' has no points (ignored)");
            }
        }
        if (con != null) YamahaWarnings(s, con, w);
        Lanes(s.Automation, "song", AutomationLane.SongParams, false);
        if (s.Channels != null)
            for (int c = 0; c < s.Channels.Count; c++)
            {
                var ch = s.Channels[c];
                if (ch == null) continue;
                Lanes(ch.Automation, $"channel {c}", AutomationLane.ChannelParams, true);
                if (con != null && c < con.Channels.Length && !SampleData.KindPlays(con.Channels[c].Kind) && con.Channels.Any(x => SampleData.KindPlays(x.Kind)) && ch.Notes != null && s.Instruments != null)
                {
                    var used = ch.Notes.Where(n => n != null).Select(n => n.Instrument ?? ch.Instrument).Distinct()
                        .Select(id => s.Instruments.FirstOrDefault(i => i != null && i.Id == id)).FirstOrDefault(i => i?.Sample != null);
                    if (used != null) w.Add($"channel {c}: instrument {used.Id} ('{used.Name}') has a sample, but a '{con.Channels[c].Kind}' channel cannot play samples (its sample is ignored here)");
                }
                if (ch.Duck is { } d && (d.Source < 0 || d.Source >= s.Channels.Count || d.Source == c))
                    w.Add($"channel {c}: duck.source {d.Source} is not another channel of this song (ducking ignored)");
                if (ch.ReverbSend > 0 && s.Fx?.Reverb is not { Enabled: true }) w.Add($"channel {c}: reverbSend is set but song.fx.reverb is missing or disabled");
                if (ch.DelaySend > 0 && s.Fx?.Delay is not { Enabled: true }) w.Add($"channel {c}: delaySend is set but song.fx.delay is missing or disabled");
                if (ch.ChorusSend > 0 && s.Fx?.Chorus is not { Enabled: true }) w.Add($"channel {c}: chorusSend is set but song.fx.chorus is missing or disabled");
                if (!synth && ch.Notes != null && ch.Notes.Any(n => n != null && (n.Velocity != null || n.Pan != null)))
                    w.Add($"channel {c}: note velocity / pan are ignored on console '{conName}' (studio console only)");
            }
        return w;
    }

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
