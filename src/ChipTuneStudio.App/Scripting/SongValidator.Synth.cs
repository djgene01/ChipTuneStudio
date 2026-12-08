using ChipTuneStudio.Core;

namespace ChipTuneStudio.App.Scripting;

// Validation of the synth features (filter / unison / DX, effects, sends, ducking, EQ, automation, note velocity / pan):
// nothing is dropped, out-of-range values are clamped to the ranges the engine documents.
public static partial class SongValidator
{
    public const int MaxAutomationPoints = 20_000;
    /// <summary>Channel volume: 0..1 is the normal fader range; values above 1 boost the track, up to the engine limit of 8 (the built-in showcase uses 2.2 on its drums).</summary>
    public const double MaxChannelVolume = 8;

    static double Cl(double v, double lo, double hi, double def, ref bool changed)
    {
        double r = double.IsFinite(v) ? Math.Clamp(v, lo, hi) : def;
        if (!r.Equals(v)) changed = true;
        return r;
    }

    static int Cl(int v, int lo, int hi, ref bool changed)
    {
        int r = Math.Clamp(v, lo, hi);
        if (r != v) changed = true;
        return r;
    }

    static int[] Cl(int[]? a, int[] def, int lo, int hi, ref bool changed)
    {
        if (a == null) return (int[])def.Clone();
        for (int i = 0; i < a.Length; i++) a[i] = Cl(a[i], lo, hi, ref changed);
        return a;
    }

    static string Canonical(string? value, string[] known, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        return known.FirstOrDefault(k => string.Equals(k, value.Trim(), StringComparison.OrdinalIgnoreCase)) ?? value;
    }

    /// <summary>Null-safe, clamped instrument (envelope, fm, filter, unison, sub, glide, dx, analog, drum). True if a value had to be changed.</summary>
    public static bool RepairInstrument(Instrument ins)
    {
        bool c = false;
        ins.Name ??= "";
        ins.For ??= "";
        ins.Sustain = double.IsFinite(ins.Sustain) ? Math.Clamp(ins.Sustain, 0, 1) : 1;
        if (ins.Fm is { } fm)
        {
            fm.Operators ??= new();
            fm.Operators.RemoveAll(o => o == null);
            foreach (var o in fm.Operators) o.Wave = Cl(o.Wave, 0, 7, ref c);   // OPL operator waveform
        }

        if (ins.Filter is { } f)
        {
            f.Type = Canonical(f.Type, SynthFeatures.FilterTypes, "lowpass");
            f.CutoffHz = Cl(f.CutoffHz, 16, 19800, 2000, ref c);
            f.Resonance = Cl(f.Resonance, 0, 1, 0.2, ref c);
            f.EnvAmount = Cl(f.EnvAmount, -96, 96, 0, ref c);
            f.AttackMs = Cl(f.AttackMs, 0, 60000, ref c);
            f.DecayMs = Cl(f.DecayMs, 0, 60000, ref c);
            f.Sustain = Cl(f.Sustain, 0, 1, 0, ref c);
            f.ReleaseMs = Cl(f.ReleaseMs, 0, 60000, ref c);
            f.KeyTrack = Cl(f.KeyTrack, 0, 1, 0, ref c);
            f.LfoRateHz = Cl(f.LfoRateHz, 0, 50, 0, ref c);
            f.LfoDepth = Cl(f.LfoDepth, 0, 48, 0, ref c);
            f.Drive = Cl(f.Drive, 0, 1, 0, ref c);
            f.VelocityAmount = Cl(f.VelocityAmount, -96, 96, 0, ref c);
        }
        if (ins.Distortion is { } d)
        {
            d.Type = Canonical(d.Type, SynthFeatures.DistortionTypes, "soft");
            d.Amount = Cl(d.Amount, 0, 1, 0.5, ref c);
            d.Mix = Cl(d.Mix, 0, 1, 1, ref c);
            d.CrushBits = Cl(d.CrushBits, 0, 16, ref c);
            d.Downsample = Cl(d.Downsample, 1, 64, ref c);
        }
        if (ins.EnvelopeCurve != null)
        {
            string ec = Canonical(ins.EnvelopeCurve, SynthFeatures.EnvelopeCurves, "linear");
            ins.EnvelopeCurve = ec == "linear" ? null : ec;   // linear is the default and is not stored
        }
        if (ins.Unison is { } u)
        {
            u.Voices = Cl(u.Voices, 1, 7, ref c);
            u.DetuneCents = Cl(u.DetuneCents, 0, 100, 12, ref c);
            u.Spread = Cl(u.Spread, 0, 1, 0.5, ref c);
        }
        ins.SubLevel = Cl(ins.SubLevel, 0, 1, 0, ref c);
        ins.GlideMs = Cl(ins.GlideMs, 0, 60000, ref c);
        if (ins.Dx is { } dx)
        {
            dx.Operators ??= new();
            dx.Operators.RemoveAll(o => o == null);
            dx.Algorithm = Cl(dx.Algorithm, 1, 32, ref c);
            dx.Feedback = Cl(dx.Feedback, 0, 7, ref c);
            dx.Transpose = Cl(dx.Transpose, 0, 48, ref c);
            dx.PitchRates = Cl(dx.PitchRates, new[] { 99, 99, 99, 99 }, 0, 99, ref c);
            dx.PitchLevels = Cl(dx.PitchLevels, new[] { 50, 50, 50, 50 }, 0, 99, ref c);
            dx.LfoSpeed = Cl(dx.LfoSpeed, 0, 99, ref c);
            dx.LfoDelay = Cl(dx.LfoDelay, 0, 99, ref c);
            dx.LfoPmd = Cl(dx.LfoPmd, 0, 99, ref c);
            dx.LfoAmd = Cl(dx.LfoAmd, 0, 99, ref c);
            dx.LfoWave = Cl(dx.LfoWave, 0, 5, ref c);
            dx.PitchModSens = Cl(dx.PitchModSens, 0, 7, ref c);
            foreach (var op in dx.Operators)
            {
                op.Rates = Cl(op.Rates, new[] { 99, 99, 99, 99 }, 0, 99, ref c);
                op.Levels = Cl(op.Levels, new[] { 99, 99, 99, 0 }, 0, 99, ref c);
                op.OutputLevel = Cl(op.OutputLevel, 0, 99, ref c);
                op.Mode = Cl(op.Mode, 0, 1, ref c);
                op.Coarse = Cl(op.Coarse, 0, 31, ref c);
                op.Fine = Cl(op.Fine, 0, 99, ref c);
                op.Detune = Cl(op.Detune, -7, 7, ref c);
                op.VelocitySens = Cl(op.VelocitySens, 0, 7, ref c);
                op.RateScaling = Cl(op.RateScaling, 0, 7, ref c);
                op.AmpModSens = Cl(op.AmpModSens, 0, 3, ref c);
                op.BreakPoint = Cl(op.BreakPoint, 0, 99, ref c);
                op.LeftDepth = Cl(op.LeftDepth, 0, 99, ref c);
                op.RightDepth = Cl(op.RightDepth, 0, 99, ref c);
                op.LeftCurve = Cl(op.LeftCurve, 0, 3, ref c);
                op.RightCurve = Cl(op.RightCurve, 0, 3, ref c);
            }
        }
        if (ins.Analog is { } an)
        {
            an.Oscillators ??= new();
            an.Oscillators.RemoveAll(o => o == null);
            an.RingLevel = Cl(an.RingLevel, 0, 1, 0, ref c);
            an.NoiseLevel = Cl(an.NoiseLevel, 0, 1, 0, ref c);
            an.PitchEnvAmount = Cl(an.PitchEnvAmount, -48, 48, 0, ref c);
            an.PitchEnvDecayMs = Cl(an.PitchEnvDecayMs, 1, 10000, ref c);
            an.PitchEnvTarget = Canonical(an.PitchEnvTarget, SynthFeatures.PitchEnvTargets, "all");
            an.Drift = Cl(an.Drift, 0, 1, 0, ref c);
            foreach (var o in an.Oscillators)
            {
                o.Wave = Canonical(o.Wave, SynthFeatures.AnalogWaves, "saw");
                o.Octave = Cl(o.Octave, -4, 4, ref c);
                o.Semitones = Cl(o.Semitones, -24, 24, ref c);
                o.Cents = Cl(o.Cents, -100, 100, 0, ref c);
                o.Level = Cl(o.Level, 0, 1, 1, ref c);
                o.PulseWidth = Cl(o.PulseWidth, 5, 95, 50, ref c);
            }
        }
        if (ins.Sample is { } sm)
        {
            sm.Name ??= "";
            sm.Data ??= "";
            sm.Rate = Cl(sm.Rate, SampleData.MinRate, SampleData.MaxRate, ref c);
            sm.RootNote = Cl(sm.RootNote, 0, 127, ref c);
            sm.FineTuneCents = Cl(sm.FineTuneCents, -1200, 1200, 0, ref c);
            sm.LoopStart = Cl(sm.LoopStart, -1, SampleData.MaxFrames, ref c);
            sm.LoopEnd = Cl(sm.LoopEnd, 0, SampleData.MaxFrames, ref c);
        }
        if (ins.Drum is { } dr)
        {
            dr.Type = Canonical(dr.Type, SynthFeatures.DrumTypes, "kick");
            dr.Style = Canonical(dr.Style, SynthFeatures.DrumStyles, "808");
            dr.Tune = Cl(dr.Tune, -24, 24, 0, ref c);
            dr.Decay = Cl(dr.Decay, 0, 1, 0.5, ref c);
            dr.Tone = Cl(dr.Tone, 0, 1, 0.5, ref c);
            dr.Snap = Cl(dr.Snap, 0, 1, 0.5, ref c);
            dr.Drive = Cl(dr.Drive, 0, 1, 0, ref c);
            dr.ChokeGroup = Cl(dr.ChokeGroup, 0, 16, ref c);
        }
        return c;
    }

    /// <summary>Clamp the song effects to their documented ranges. True if a value had to be changed.</summary>
    public static bool RepairFx(SongFx fx)
    {
        bool c = false;
        if (fx.Reverb is { } r)
        {
            r.Size = Cl(r.Size, 0, 1, 0.6, ref c);
            r.DecaySeconds = Cl(r.DecaySeconds, 0.1, 20, 2.2, ref c);
            r.Damping = Cl(r.Damping, 0, 1, 0.5, ref c);
            r.PreDelayMs = Cl(r.PreDelayMs, 0, 250, 15, ref c);
            r.LowCutHz = Cl(r.LowCutHz, 0, 20000, 150, ref c);
            r.Level = Cl(r.Level, 0, 2, 0.5, ref c);
        }
        if (fx.Delay is { } d)
        {
            d.TimeSteps = Cl(d.TimeSteps, 0.01, 256, 3, ref c);
            d.TimeMs = Cl(d.TimeMs, 0, 4000, 0, ref c);
            d.Feedback = Cl(d.Feedback, 0, 0.95, 0.4, ref c);
            d.LowCutHz = Cl(d.LowCutHz, 0, 20000, 200, ref c);
            d.HighCutHz = Cl(d.HighCutHz, 0, 20000, 6000, ref c);
            d.Level = Cl(d.Level, 0, 2, 0.6, ref c);
        }
        if (fx.Chorus is { } ch)
        {
            ch.RateHz = Cl(ch.RateHz, 0.01, 10, 0.6, ref c);
            ch.DepthMs = Cl(ch.DepthMs, 0, 10, 3, ref c);
            ch.Voices = Cl(ch.Voices, 1, 4, ref c);
            ch.Level = Cl(ch.Level, 0, 2, 0.7, ref c);
        }
        if (fx.Compressor is { } k)
        {
            k.ThresholdDb = Cl(k.ThresholdDb, -60, 0, -14, ref c);
            k.Ratio = Cl(k.Ratio, 1, 20, 3, ref c);
            k.AttackMs = Cl(k.AttackMs, 0.1, 500, 15, ref c);
            k.ReleaseMs = Cl(k.ReleaseMs, 1, 5000, 180, ref c);
            k.MakeupDb = Cl(k.MakeupDb, -12, 24, 0, ref c);
        }
        if (fx.Limiter is { } l)
        {
            l.CeilingDb = Cl(l.CeilingDb, -12, 0, -0.3, ref c);
            l.ReleaseMs = Cl(l.ReleaseMs, 10, 2000, 120, ref c);
        }
        return c;
    }

    /// <summary>Value range of an automation param (unknown params: any finite number).</summary>
    public static (double lo, double hi) LaneRange(string? param) => (param ?? "").ToLowerInvariant() switch
    {
        "volume" or "master.volume" or "fx.reverb.level" or "fx.delay.level" or "fx.chorus.level" => (0, 2),
        "pan" => (-1, 1),
        "cutoff" => (-96, 96),
        "pitchbend" => (-48, 48),
        "resonance" or "reverbsend" or "delaysend" or "chorussend" => (0, 1),
        "fx.delay.feedback" => (0, 0.95),
        _ => (-1e9, 1e9),
    };

    /// <summary>Null-safe, sorted, clamped automation lanes (an empty list becomes null). True if a value had to be changed.</summary>
    public static bool RepairLanes(ref List<AutomationLane>? lanes, bool channel)
    {
        if (lanes == null) return false;
        bool c = false;
        lanes.RemoveAll(l => l == null);
        foreach (var l in lanes)
        {
            l.Param = Canonical(l.Param, channel ? AutomationLane.ChannelParams : AutomationLane.SongParams, "");
            l.Curve = Canonical(l.Curve, AutomationLane.Curves, "linear");
            l.Points ??= new();
            l.Points.RemoveAll(p => p == null);
            if (l.Points.Count > MaxAutomationPoints) { l.Points.RemoveRange(MaxAutomationPoints, l.Points.Count - MaxAutomationPoints); c = true; }
            var (lo, hi) = LaneRange(l.Param);
            bool sorted = true;
            for (int i = 0; i < l.Points.Count; i++)
            {
                var p = l.Points[i];
                p.Step = Cl(p.Step, 0, MaxSteps, 0, ref c);
                p.Value = Cl(p.Value, lo, hi, Math.Clamp(0, lo, hi), ref c);
                if (i > 0 && p.Step < l.Points[i - 1].Step) sorted = false;
            }
            if (!sorted) l.Points = l.Points.OrderBy(p => p.Step).ToList(); // stable
        }
        if (lanes.Count == 0) lanes = null;
        return c;
    }

    /// <summary>Clamp a channel's sends, ducking, EQ and automation. True if a value had to be changed.</summary>
    public static bool RepairChannelExtras(Channel ch)
    {
        bool c = false;
        ch.ReverbSend = Cl(ch.ReverbSend, 0, 1, 0, ref c);
        ch.DelaySend = Cl(ch.DelaySend, 0, 1, 0, ref c);
        ch.ChorusSend = Cl(ch.ChorusSend, 0, 1, 0, ref c);
        if (ch.Duck is { } d)
        {
            d.Depth = Cl(d.Depth, 0, 1, 0.6, ref c);
            d.AttackMs = Cl(d.AttackMs, 0, 1000, 5, ref c);
            d.ReleaseMs = Cl(d.ReleaseMs, 1, 5000, 180, ref c);
        }
        if (ch.Eq is { } e)
        {
            e.LowCutHz = Cl(e.LowCutHz, 0, 20000, 0, ref c);
            e.HighCutHz = Cl(e.HighCutHz, 0, 20000, 0, ref c);
            e.LowShelfDb = Cl(e.LowShelfDb, -24, 24, 0, ref c);
            e.HighShelfDb = Cl(e.HighShelfDb, -24, 24, 0, ref c);
            e.LowShelfHz = Cl(e.LowShelfHz, 20, 20000, 200, ref c);
            e.HighShelfHz = Cl(e.HighShelfHz, 20, 20000, 4000, ref c);
        }
        var lanes = ch.Automation;
        if (RepairLanes(ref lanes, true)) c = true;
        ch.Automation = lanes;
        return c;
    }

    /// <summary>Clamp optional note velocity (0..127) and pan (-1..1). True if a value had to be changed.</summary>
    public static bool RepairNoteExtras(Note n)
    {
        bool c = false;
        if (n.Velocity is { } v) n.Velocity = Cl(v, 0, 127, ref c);
        if (n.Pan is { } p)
        {
            if (!double.IsFinite(p)) { n.Pan = null; c = true; }
            else n.Pan = Cl(p, -1, 1, 0, ref c);
        }
        return c;
    }
}
