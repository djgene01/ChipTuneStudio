using System.Text.Json.Serialization;

namespace ChipTuneStudio.Core;

// Data model of the analog-style multi-oscillator patch and the synthesised drum-machine voice (studio console).

/// <summary>One oscillator of an analog-style patch.</summary>
public sealed class AnalogOsc
{
    /// <summary>"saw", "pulse" (alias "square"), "triangle" or "sine".</summary>
    public string Wave { get; set; } = "saw";
    /// <summary>Octave shift -4..4.</summary>
    public int Octave { get; set; }
    /// <summary>Semitone shift -24..24 (7 = a fifth up).</summary>
    public int Semitones { get; set; }
    /// <summary>Fine detune in cents -100..100.</summary>
    public double Cents { get; set; }
    /// <summary>Mixer level 0..1.</summary>
    public double Level { get; set; } = 1;
    /// <summary>Pulse width in percent 5..95 (pulse wave; the instrument's pwmDepth / pwmRate modulate it).</summary>
    public double PulseWidth { get; set; } = 50;
}

/// <summary>
/// Analog-style subtractive voice (studio console): up to three oscillators with their own wave / tuning / level,
/// hard sync, ring modulation, noise, a pitch envelope and oscillator drift. It runs through the instrument's
/// filter, amplitude ADSR, unison (stacks the whole oscillator set), glide, vibrato and pwmDepth / pwmRate.
/// Takes precedence over wave / waveData / fm; instrument.dx and instrument.drum take precedence over it.
/// </summary>
public sealed class AnalogPatch
{
    /// <summary>1..3 oscillators (extra ones are ignored).</summary>
    public List<AnalogOsc> Oscillators { get; set; } = new();
    /// <summary>Hard sync: oscillator 2 restarts whenever oscillator 1 completes a cycle (tune or sweep osc 2 upwards for the classic sync sound).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Sync { get; set; }
    /// <summary>Level 0..1 of the ring modulation osc 1 x osc 2 (bells, metallic tones).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double RingLevel { get; set; }
    /// <summary>White noise level 0..1.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double NoiseLevel { get; set; }
    /// <summary>Pitch envelope depth in semitones (-48..48): the pitch starts this far off and decays to the note.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double PitchEnvAmount { get; set; }
    /// <summary>Pitch envelope decay time in ms (1..10000).</summary>
    public int PitchEnvDecayMs { get; set; } = 200;
    /// <summary>Which oscillators the pitch envelope moves: "all", "osc2" (sync sweeps) or "osc3".</summary>
    public string PitchEnvTarget { get; set; } = "all";
    /// <summary>Oscillator drift 0..1: a small random detune per note and oscillator (up to about 8 cents), like an analog synth that is never quite in tune.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Drift { get; set; }
}

/// <summary>
/// Synthesised drum-machine voice (studio console) in the style of the classic analog drum machines. Every hit is a
/// one-shot (the note length does not matter); the note volume is the accent. A note above / below the instrument's
/// defaultNote re-tunes the drum by that many semitones. The instrument's filter still applies; its ADSR does not.
/// Takes precedence over analog / wave / waveData / fm; instrument.dx takes precedence over it.
/// </summary>
public sealed class DrumPatch
{
    /// <summary>"kick", "snare", "clap", "rim", "hat", "openhat", "tom", "cowbell", "clave", "crash", "ride", "shaker", or the hand-percussion
    /// types "conga" (also bongos), "timbale", "tambourine", "triangle", "whistle", "guiro", "cuica", "vibraslap" (these ignore the style).</summary>
    public string Type { get; set; } = "kick";
    /// <summary>"808" (round, boomy, sine and metallic-square based) or "909" (punchier, brighter, more noise and drive).</summary>
    public string Style { get; set; } = "808";
    /// <summary>Tuning in semitones -24..24.</summary>
    public double Tune { get; set; }
    /// <summary>Decay 0..1 (short .. long; the time range depends on the drum).</summary>
    public double Decay { get; set; } = 0.5;
    /// <summary>Tone 0..1 (dark .. bright).</summary>
    public double Tone { get; set; } = 0.5;
    /// <summary>Snap 0..1: kick / tom = attack punch (pitch sweep), snare = "snappy" noise amount, clap = tightness, cymbals = noise mixed into the metal.</summary>
    public double Snap { get; set; } = 0.5;
    /// <summary>Saturation 0..1.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Drive { get; set; }
    /// <summary>Choke group 0..16 (0 = none): a hit cuts off ringing drums of the same group on the same track (closed hat chokes the open hat).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ChokeGroup { get; set; }
}

public static partial class SynthFeatures
{
    public static readonly string[] AnalogWaves = { "saw", "pulse", "square", "triangle", "sine" };
    public static readonly string[] PitchEnvTargets = { "all", "osc2", "osc3" };
    public static readonly string[] DrumTypes = { "kick", "snare", "clap", "rim", "hat", "openhat", "tom", "cowbell", "clave", "crash", "ride", "shaker",
        "conga", "timbale", "tambourine", "triangle", "whistle", "guiro", "cuica", "vibraslap" };
    public static readonly string[] DrumStyles = { "808", "909" };

    static void AnalogDrumWarnings(Instrument ins, string who, List<string> w)
    {
        if (ins.Analog is { } a)
        {
            if (a.Oscillators == null || a.Oscillators.Count == 0) w.Add($"{who}: analog.oscillators is empty (the analog patch is ignored)");
            else
            {
                if (a.Oscillators.Count > 3) w.Add($"{who}: analog.oscillators has {a.Oscillators.Count} entries; only the first 3 are used");
                for (int i = 0; i < a.Oscillators.Count && i < 3; i++)
                    if (a.Oscillators[i] is { } o && !AnalogWaves.Contains((o.Wave ?? "").ToLowerInvariant()))
                        w.Add($"{who}: analog oscillator {i + 1} has unknown wave '{o.Wave}' (using saw); valid: {string.Join(", ", AnalogWaves)}");
                if (a.Oscillators.Take(3).All(o => o == null || !(o.Level > 0)) && !(a.NoiseLevel > 0) && !(a.RingLevel > 0))
                    w.Add($"{who}: every analog oscillator level is 0 and there is no noise / ring - the patch is silent");
                if ((a.Sync || a.RingLevel > 0) && a.Oscillators.Count < 2) w.Add($"{who}: analog sync / ringLevel need at least 2 oscillators (ignored)");
            }
            if (!PitchEnvTargets.Contains((a.PitchEnvTarget ?? "").ToLowerInvariant()))
                w.Add($"{who}: unknown analog.pitchEnvTarget '{a.PitchEnvTarget}' (using all); valid: {string.Join(", ", PitchEnvTargets)}");
            if (ins.Dx != null || ins.Drum != null) w.Add($"{who}: analog is ignored because the instrument also has a {(ins.Dx != null ? "dx" : "drum")} patch");
        }
        if (ins.Drum is { } d)
        {
            if (!DrumTypes.Contains((d.Type ?? "").ToLowerInvariant()))
                w.Add($"{who}: unknown drum.type '{d.Type}' (using kick); valid: {string.Join(", ", DrumTypes)}");
            if (!DrumStyles.Contains((d.Style ?? "").ToLowerInvariant()))
                w.Add($"{who}: unknown drum.style '{d.Style}' (using 808); valid: {string.Join(", ", DrumStyles)}");
            if (ins.Dx != null) w.Add($"{who}: drum is ignored because the instrument also has a dx patch");
        }
    }
}
