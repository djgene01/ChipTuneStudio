using System.Globalization;
using System.Text.Json.Nodes;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App.Audio;

/// <summary>
/// Turns the engine's render measurements into something a composer who cannot hear the mix can act on:
/// a short summary, and plain-language hints (clipping, loudness, spectral balance, lost or dominating tracks).
/// </summary>
public static class MixAdvisor
{
    /// <summary>Longest render (seconds) that gets the full analysis (LUFS + spectrum keep per-sample buffers in memory).</summary>
    public const double MaxAnalyzeSeconds = 900;

    static string F(double v, string fmt = "0.0") => v.ToString(fmt, CultureInfo.InvariantCulture);

    /// <summary>Render a song nobody else is mutating (a clone) and measure it.</summary>
    public static RenderAnalysis Analyze(Song song, ConsoleTemplate con, double tailSeconds = 1.5, int fromStep = 0, int toStep = -1)
    {
        Renderer.RenderAnalyzed(song, con, fromStep, toStep, tailSeconds, out RenderAnalysis a);
        return a;
    }

    /// <summary>The few numbers that say whether a render is healthy.</summary>
    public static JsonObject Summary(RenderAnalysis a)
    {
        var warnings = new JsonArray();
        foreach (string w in a.Warnings) warnings.Add(w);
        return new JsonObject
        {
            ["peakDb"] = a.PeakDb,
            ["lufs"] = a.Lufs,
            ["crestDb"] = a.CrestDb,
            ["clippedSamples"] = a.ClippedSamples,
            ["limiterMode"] = a.LimiterMode,
            ["limiterDrive"] = a.LimiterDrive,
            ["limiterOverdriven"] = a.LimiterOverdriven,
            ["limiterGainReductionDb"] = a.LimiterGainReductionDb,
            ["compressorGainReductionDb"] = a.CompressorGainReductionDb,
            ["warnings"] = warnings,
        };
    }

    /// <summary>Summary of audio that was rendered without per-channel statistics (looped exports).</summary>
    public static JsonObject SummaryOfAudio(float[] audio, Song song, ConsoleTemplate con, double limiterDrive)
    {
        RenderAnalysis a;
        if (audio.Length / 2.0 / Renderer.SampleRate <= MaxAnalyzeSeconds) a = Renderer.AnalyzeAudio(audio);
        else
        {
            // very long renders: peak and clipping only
            double peak = 0;
            int clipped = 0;
            foreach (float f in audio)
            {
                double v = Math.Abs(f);
                if (v > peak) peak = v;
                if (v >= 0.9999) clipped++;
            }
            a = new RenderAnalysis { Peak = Math.Round(peak, 4), PeakDb = peak > 1e-9 ? Math.Round(20 * Math.Log10(peak), 2) : null, ClippedSamples = clipped };
        }
        bool lookahead = song.Fx?.Limiter is { Enabled: true };
        a.LimiterMode = lookahead ? "lookahead" : "tanh";
        a.LimiterDrive = Math.Round(limiterDrive, 4);
        a.LimiterOverdriven = !lookahead && limiterDrive > Renderer.LimiterOverdrive;
        a.Warnings.AddRange(SynthFeatures.FindWarnings(song, con));
        if (a.LimiterOverdriven)
            a.Warnings.Add($"the mix drives the output soft clipper (pre-limiter peak {F(limiterDrive, "0.00")}, full scale = 1.00): lower note / track volumes, or enable song.fx.limiter for a clean look-ahead limiter");
        if (a.ClippedSamples > 0) a.Warnings.Add($"{a.ClippedSamples} samples reach full scale");
        var s = Summary(a);
        // the gain reductions were not measured on this path
        s.Remove("limiterGainReductionDb");
        s.Remove("compressorGainReductionDb");
        return s;
    }

    /// <summary>The whole RenderAnalysis (engine field names) with a "hints" array added: what a script's "analyze": true gets.</summary>
    public static JsonObject Full(RenderAnalysis a)
    {
        var o = JsonNode.Parse(a.ToJson(false))!.AsObject();
        var hints = new JsonArray();
        foreach (string h in Hints(a)) hints.Add(h);
        o["hints"] = hints;
        return o;
    }

    /// <summary>{summary, hints, analysis}: what analyze_mix returns.</summary>
    public static JsonObject Report(RenderAnalysis a)
    {
        var hints = new JsonArray();
        foreach (string h in Hints(a)) hints.Add(h);
        return new JsonObject
        {
            ["summary"] = Summary(a),
            ["hints"] = hints,
            ["analysis"] = JsonNode.Parse(a.ToJson(false)),
        };
    }

    /// <summary>One line for a status bar: "-12.5 LUFS · PEAK -0.5 DB · CLIP 0".</summary>
    public static string StatusLine(RenderAnalysis a) =>
        a.PeakDb == null ? "SILENT"
        : $"{(a.Lufs is { } l ? F(l) : "?")} LUFS · PEAK {F(a.PeakDb.Value)} DB" +
          (a.ClippedSamples > 0 ? $" · CLIP {a.ClippedSamples}" : "") + (a.LimiterOverdriven ? " · TOO HOT" : "");

    /// <summary>Plain-language mix advice. Never empty.</summary>
    public static List<string> Hints(RenderAnalysis a)
    {
        var h = new List<string>();
        if (!a.AllSamplesFinite)
            h.Add("The render contains non-finite samples (a numeric blow-up): lower filter resonance / delay feedback and check extreme instrument values.");
        if (a.PeakDb == null)
        {
            h.Add("The render is silent: no audible notes. Check mutes, track and note volumes, and that notes lie inside lengthSteps.");
            return h;
        }

        // ---- master level
        bool lookahead = a.LimiterMode == "lookahead";
        if (a.LimiterOverdriven)
        {
            double over = 20 * Math.Log10(Math.Max(1e-9, a.LimiterDrive));
            h.Add($"Master is too hot: the mix peaks at {F(a.LimiterDrive, "0.00")} (+{F(over)} dB over full scale) before the output soft clipper, which audibly squashes and distorts it. " +
                  $"Lower the track volumes by about {Math.Ceiling(over + 1):0} dB (set_channel volume), or enable the look-ahead limiter (set_effects {{\"limiter\":{{}}}}) for clean limiting.");
        }
        if (a.ClippedSamples > 0)
            h.Add($"Master is clipping: {a.ClippedSamples} samples reach full scale. " +
                  (lookahead ? "Lower the limiter ceiling (e.g. ceilingDb -0.5) or the track volumes." : "Enable the limiter (set_effects {\"limiter\":{}}) or lower track volumes."));
        if (lookahead && a.LimiterGainReductionDb > 6)
            h.Add($"The limiter is working hard: up to {F(a.LimiterGainReductionDb)} dB of gain reduction (more than about 6 dB starts to pump and dull the mix). Lower track volumes or the compressor's makeupDb.");
        if (a.CompressorGainReductionDb > 10)
            h.Add($"The master compressor reduces the level by up to {F(a.CompressorGainReductionDb)} dB - heavy squashing. Raise thresholdDb or lower the ratio.");
        if (a.Lufs is { } lufs)
        {
            if (lufs < -20)
                h.Add($"The mix is quiet: {F(lufs)} LUFS (typical masters are -14..-9). Raise track volumes" +
                      (lookahead ? ", or add compressor makeupDb - the limiter catches the peaks." : "; with the limiter enabled you can push levels without distortion."));
            else if (lufs > -8)
                h.Add($"The mix is very loud: {F(lufs)} LUFS (typical masters are -14..-9). It will sound dense and fatiguing; lower track volumes or compressor makeupDb.");
        }
        if (a.CrestDb is { } crest && crest < 6 && a.Channels.Count(c => !c.Muted && c.RmsDb != null) > 1)
            h.Add($"Very low crest factor ({F(crest)} dB): the mix has almost no dynamics (dense sustained sounds or heavy limiting).");

        // ---- spectral balance
        double Pct(params string[] names) => a.Spectrum.Where(b => names.Contains(b.Name)).Sum(b => b.Percent);
        if (a.Spectrum.Count > 0)
        {
            double low = Pct("sub", "bass"), high = Pct("presence", "brilliance", "air");
            if (low > 70)
                h.Add($"The low end dominates: {F(low, "0")} % of the energy is below 150 Hz (sub + bass bands). Lower the bass / sub / kick tracks, or cut lows on other tracks (set_channel eq {{\"lowCutHz\":150}}).");
            else if (low < 3)
                h.Add($"The mix is thin: only {F(low)} % of the energy is below 150 Hz. Add or raise a bass / sub / kick part.");
            var top = a.Spectrum.OrderByDescending(b => b.Percent).First();
            if (top.Percent > 60 && !(low > 70 && top.Name is "sub" or "bass"))
                h.Add($"The {top.Name} band ({F(top.LowHz, "0")}-{F(top.HighHz, "0")} Hz) dominates with {F(top.Percent, "0")} % of the energy: the parts playing there mask each other. Spread parts over octaves or lower the loudest of them.");
            if (high < 1.5)
                h.Add($"The mix is dull: only {F(high)} % of the energy is above 2.5 kHz. Add hats / brighter instruments, open filter cutoffs, or raise highs (set_channel eq {{\"highShelfDb\":4}}).");
            else if (high > 45)
                h.Add($"The mix is harsh: {F(high, "0")} % of the energy is above 2.5 kHz. Lower hats / noise / bright leads or close filter cutoffs.");
        }

        // ---- tracks
        var active = a.Channels.Where(c => !c.Muted && c.Notes > 0).ToList();
        foreach (var c in active.Where(c => c.RmsDb == null))
            h.Add($"Track '{c.Name}' has {c.Notes} notes but makes no sound (track volume 0, notes after the song end, or a silent instrument).");
        var sounding = active.Where(c => c.RmsDb != null).OrderByDescending(c => c.RmsDb!.Value).ToList();
        if (sounding.Count > 1)
        {
            var loudest = sounding[0];
            foreach (var c in sounding.Skip(1))
            {
                double below = loudest.RmsDb!.Value - c.RmsDb!.Value;
                if (below >= 20)
                    h.Add($"Track '{c.Name}' is {F(below, "0")} dB below the loudest track ('{loudest.Name}') and is probably inaudible: raise its volume or note volumes.");
            }
            if (sounding.Count > 2 && loudest.RmsDb!.Value - sounding[1].RmsDb!.Value >= 12)
                h.Add($"Track '{loudest.Name}' dominates: it is {F(loudest.RmsDb!.Value - sounding[1].RmsDb!.Value, "0")} dB louder than every other track. Lower its volume.");
        }

        // ---- stereo / dc
        if (a.StereoWidth > 1)
            h.Add($"Stereo width {F(a.StereoWidth, "0.00")}: more side than mid signal - parts may cancel on mono speakers. Reduce extreme pans / unison spread / chorus level.");
        if (Math.Abs(a.DcOffset) > 0.05)
            h.Add($"DC offset {F(a.DcOffset, "0.000")}: the waveform is not centred (costs headroom). A low cut (set_channel eq {{\"lowCutHz\":30}}) on the offending track removes it.");

        if (h.Count == 0)
            h.Add($"No obvious problems: peak {F(a.PeakDb.Value)} dB, {(a.Lufs is { } l2 ? F(l2) + " LUFS" : "loudness not measurable (too short)")}, no clipping, balanced spectrum and track levels.");
        return h;
    }
}
