using ChipTuneStudio.Core;

namespace ChipTuneStudio.Cli;

// Checks of the Yamaha FM consoles: adlib (OPL2), opl3 (OPL3), x68000 (OPM + ADPCM).
static partial class SelfTest
{
    /// <summary>One note of a custom FM patch (instrument id 900) on a channel of a console, as mono samples.</summary>
    static float[] FmNote(string console, int channel, FmPatch patch, int pitch = 57, string kind = "opl2")
    {
        var con = Consoles.Get(console);
        var s = con.CreateSong("t");
        s.EchoEnabled = false; s.Bpm = 120; s.LengthSteps = 16;
        s.Channels[channel].Pan = 0;
        s.Instruments.Add(new Instrument { Id = 900, Name = "probe fm", For = kind, Fm = patch });
        s.Channels[channel].Notes.Add(new Note { Step = 0, Length = 8, Pitch = pitch, Volume = 15, Instrument = 900 });
        var a = Renderer.Render(s, con);
        var m = new float[a.Length / 2];
        for (int i = 0; i < m.Length; i++) m[i] = (a[2 * i] + a[2 * i + 1]) * 0.5f;
        return m;
    }

    static FmOperator Flat(double mult = 1, int level = 0, int wave = 0) =>
        new() { Multiple = mult, Level = level, AttackMs = 0, DecayMs = 400, Sustain = 1, ReleaseMs = 50, Wave = wave };

    static void Yamaha()
    {
        Check(Consoles.All.Count == 16 && Consoles.All[^1].Id == Consoles.StudioId, $"yamaha: {Consoles.All.Count} consoles, studio last");
        var layout = new Dictionary<string, (int channels, bool stereo, string song)>
        {
            ["smsfm"] = (13, false, "Graveyard Gauntlet"), ["adlib"] = (9, false, "Turbo Button"), ["opl3"] = (12, true, "Sixteen Bit Sunrise"), ["x68000"] = (9, true, "Neon Arcade Run"),
        };
        foreach (var (id, (channels, stereo, name)) in layout)
        {
            var con = Consoles.Get(id);
            var song = ExampleSongs.Create(con);
            var ins = con.CreateSong().Instruments;
            Check(con.Channels.Length == channels && con.Stereo == stereo && con.Channels.All(c => c.Polyphony == 1) && !con.SupportsSynthFeatures,
                $"{id}: {channels} monophonic channels, {(stereo ? "stereo" : "mono")}");
            Check(ins.Count is >= 15 and <= 32 && ins.Select(i => i.Name).Distinct().Count() == ins.Count &&
                  new[] { "kick", "snare", "hat", "tom" }.All(d => ins.Any(i => i.DefaultNote != null && i.Name.Contains(d, StringComparison.OrdinalIgnoreCase))),
                $"{id}: {ins.Count} instruments with kick / snare / hat / tom");
            Check(con.Channels.All(c => ins.Any(i => i.Name == c.DefaultInstrument && Probe.KindOk(i.For, c.Kind))), $"{id}: every channel's default instrument exists and suits it");

            Check(song.Name == name && ProjectIO.FindProblem(song) == null && SynthFeatures.FindWarnings(song, con).Count == 0, $"{id}: example '{song.Name}' has no problems or warnings");
            var a = Renderer.RenderAnalyzed(song, con, 0, -1, 1.5, out var an);
            Check(an.AllSamplesFinite && an.Rms > 0.05 && an.Peak < 0.9 && an.ClippedSamples == 0 && !an.LimiterOverdriven,
                F($"{id}: example is audible and not overdriven (rms {an.Rms:0.000}, peak {an.Peak:0.000}, {an.Lufs} LUFS)"));
            Check(a.AsSpan().SequenceEqual(Renderer.Render(song, con, 0, -1, 1.5)), $"{id}: two renders are bit-identical");
            Check(a.AsSpan().SequenceEqual(Renderer.Render(ProjectIO.FromJson(ProjectIO.ToJson(song)), con, 0, -1, 1.5)), $"{id}: example survives a JSON round trip unchanged");
            if (stereo)
            {
                bool wide = false;
                for (int i = 0; i < a.Length; i += 2) if (Math.Abs(a[i] - a[i + 1]) > 1e-3) { wide = true; break; }
                Check(wide, $"{id}: the example uses the stereo field");
            }

            var bad = new List<string>();
            double lo = double.MaxValue, hi = 0;
            foreach (var i in ins)
            {
                var r = Probe.Measure(con, i, null, 4, out var audio);
                if (!audio.All(float.IsFinite) || r.Peak < 0.05 || r.Peak > 0.3 || r.RingSeconds > 3.5) bad.Add(F($"{i.Name} (peak {r.Peak:0.000}, ring {r.RingSeconds:0.0} s)"));
                lo = Math.Min(lo, r.Peak); hi = Math.Max(hi, r.Peak);
            }
            Check(bad.Count == 0, F($"{id}: every instrument sounds and is balanced (peaks {lo:0.000}..{hi:0.000})") + (bad.Count > 0 ? ": " + string.Join("; ", bad) : ""));
        }

        // model: the OPL fields are only written when used, so existing projects and catalog entries keep their JSON
        string gen = ProjectIO.ToJson(ExampleSongs.Create("genesis")!);
        Check(!gen.Contains("\"wave\": 0") && !gen.Contains("\"tremolo\"") && !gen.Contains("\"vibrato\":") && !gen.Contains("\"noise\":"), "yamaha: fm JSON of the existing consoles is unchanged (no wave / tremolo / vibrato / noise keys)");
        string opl = ProjectIO.ToJson(ExampleSongs.Create("opl3")!);
        Check(opl.Contains("\"wave\": 7") && opl.Contains("\"tremolo\": true") && opl.Contains("\"vibrato\": true") && opl.Contains("\"noise\": true"), "yamaha: wave / tremolo / vibrato / noise are stored when used");

        // OPL waveforms: all eight differ on the OPL3; the OPL2 only has 0..3 (wave & 3)
        double a3 = Music.Freq(57);
        FmPatch Add(int wave) => new() { Algorithm = 1, Operators = { Flat(1, 127), Flat(1, 0, wave) } };
        var waves = Enumerable.Range(0, 8).Select(w => FmNote("opl3", 6, Add(w))).ToArray();
        bool distinct = true;
        for (int i = 0; i < 8; i++)
            for (int j = i + 1; j < 8; j++)
            {
                double diff = 0, e = 0;
                for (int n = 4410; n < 22050; n++) { diff += Math.Pow(waves[i][n] - waves[j][n], 2); e += Math.Pow(waves[i][n], 2); }
                if (diff < e * 0.01) distinct = false;
            }
        Check(distinct, "opl3: the 8 operator waveforms all sound different");
        double h2 = PowerAt(waves[0], 2 * a3, 0.1, 0.45) / PowerAt(waves[0], a3, 0.1, 0.45), h2half = PowerAt(waves[1], 2 * a3, 0.1, 0.45) / PowerAt(waves[1], a3, 0.1, 0.45);
        Check(h2 < 1e-4 && h2half > 0.05, F($"opl3: wave 0 is a pure sine, wave 1 (half sine) adds the octave ({h2half:0.00} of the fundamental)"));
        Check(PowerAt(waves[2], a3, 0.1, 0.45) < 1e-3 * PowerAt(waves[2], 2 * a3, 0.1, 0.45), "opl3: wave 2 (absolute sine) sounds an octave up");
        Check(FmNote("adlib", 0, Add(6)).AsSpan().SequenceEqual(FmNote("adlib", 0, Add(2))) && !FmNote("adlib", 0, Add(1)).AsSpan().SequenceEqual(FmNote("adlib", 0, Add(0))),
            "adlib: has waveforms 0..3 only (wave 6 plays as wave 2)");
        Check(FmNote("smsfm", 0, Add(2), 57, "opll").AsSpan().SequenceEqual(FmNote("smsfm", 0, Add(0), 57, "opll")) && !FmNote("smsfm", 0, Add(1), 57, "opll").AsSpan().SequenceEqual(FmNote("smsfm", 0, Add(0), 57, "opll")),
            "smsfm: has waveforms 0..1 only (wave 2 plays as wave 0, wave 1 is half-sine)");

        // algorithms: FM vs additive, feedback, tremolo / vibrato, noise
        FmPatch Two(int alg, int fb = 0) => new() { Algorithm = alg, Feedback = fb, Operators = { Flat(2, 24), Flat(1, 0) } };
        var fm = FmNote("adlib", 0, Two(0));
        var additive = FmNote("adlib", 0, Two(1));
        Check(PowerAt(fm, 3 * a3, 0.1, 0.45) > 100 * PowerAt(additive, 3 * a3, 0.1, 0.45) && PowerAt(additive, 2 * a3, 0.1, 0.45) > 1e-6,
            "adlib: algorithm 0 (FM) creates sidebands, algorithm 1 (additive) only sounds the two operators");
        Check(!FmNote("adlib", 0, Two(1, 6)).AsSpan().SequenceEqual(additive), "adlib: feedback changes the tone");
        var steady = FmNote("adlib", 0, new FmPatch { Algorithm = 1, Operators = { Flat(1, 127), Flat() } });
        var trem = FmNote("adlib", 0, new FmPatch { Algorithm = 1, Operators = { Flat(1, 127), new FmOperator { Sustain = 1, ReleaseMs = 50, Tremolo = true } } });
        var vib = FmNote("adlib", 0, new FmPatch { Algorithm = 1, Operators = { Flat(1, 127), new FmOperator { Sustain = 1, ReleaseMs = 50, Vibrato = true } } });
        double dip = Rms(trem, 0.36, 0.42) / Rms(trem, 0.24, 0.30);
        Check(Math.Abs(Rms(steady, 0.36, 0.42) / Rms(steady, 0.24, 0.30) - 1) < 0.01 && Math.Abs(dip - 1) > 0.03 && !vib.AsSpan().SequenceEqual(steady),
            F($"adlib: tremolo modulates the level ({dip:0.00}) and vibrato the pitch; a plain operator is steady"));
        var hat = FmNote("adlib", 8, new FmPatch { Algorithm = 1, Noise = true, Operators = { Flat(1, 127), Flat() } }, 96);
        Check(Rms(hat, 0.05, 0.4) > 0.02 && PowerAt(hat, 5000, 0.05, 0.4) > 1e-9 && PowerAt(hat, 9000, 0.05, 0.4) > 1e-9, "adlib: patch.noise turns the last operator into noise");

        // 4-operator patches: play fully on a 4-op channel, as their first two operators on a 2-op channel (with a warning)
        var four = new FmPatch { Algorithm = 2, Operators = { Flat(1, 127), Flat(1, 0), Flat(1, 127), Flat(3, 0) } };
        var on4 = FmNote("opl3", 0, four, 57, "opl4");
        var on2 = FmNote("opl3", 6, four, 57, "opl4");
        var firstTwo = FmNote("opl3", 6, new FmPatch { Algorithm = 0, Operators = { Flat(1, 127), Flat(1, 0) } });
        Check(PowerAt(on4, 3 * a3, 0.1, 0.45) > 100 * PowerAt(on2, 3 * a3, 0.1, 0.45) && on2.AsSpan().SequenceEqual(firstTwo),
            "opl3: a 4-operator patch plays all operators on a '4-Op' channel and its first two on a 2-operator channel");
        var algs = Enumerable.Range(0, 4).Select(al => FmNote("opl3", 0, new FmPatch { Algorithm = al, Operators = { Flat(1, 20), Flat(2, 18), Flat(3, 16), Flat(1, 0) } }, 57, "opl4")).ToArray();
        Check(Enumerable.Range(0, 4).All(i => Enumerable.Range(i + 1, 3 - i).All(j => !algs[i].AsSpan().SequenceEqual(algs[j]))), "opl3: the four 4-operator algorithms differ");
        var ws = Consoles.Get("opl3").CreateSong("w");
        ws.Channels[6].Notes.Add(new Note { Step = 0, Length = 4, Pitch = 60, Instrument = ws.FindInstrument("4-Op Lead")!.Id });
        Check(SynthFeatures.FindWarnings(ws, Consoles.Get("opl3")).Any(w => w.Contains("4-operator patch on a 2-operator channel")), "opl3: FindWarnings reports a 4-operator patch on a 2-operator channel");
        var wa = Consoles.Get("adlib").CreateSong("w");
        wa.Instruments.Add(new Instrument { Id = 900, Name = "w6", For = "opl2", Fm = Add(6) });
        wa.Channels[0].Notes.Add(new Note { Step = 0, Length = 4, Pitch = 60, Instrument = 900 });
        Check(SynthFeatures.FindWarnings(wa, Consoles.Get("adlib")).Any(w => w.Contains("waveforms above 3")), "adlib: FindWarnings reports OPL3-only waveforms");
        var wm = Consoles.Get("smsfm").CreateSong("w");
        wm.Instruments.Add(new Instrument { Id = 900, Name = "w2", For = "opll", Fm = Add(2) });
        wm.Channels[0].Notes.Add(new Note { Step = 0, Length = 4, Pitch = 60, Instrument = 900 });
        Check(SynthFeatures.FindWarnings(wm, Consoles.Get("smsfm")).Any(w => w.Contains("waveforms above 1")), "smsfm: FindWarnings reports waveforms above 1 on OPLL");

        // x68000: noise only on FM 8, ADPCM has fixed rates and no volume register
        var noisePatch = new FmPatch { Algorithm = 7, Noise = true, Operators = { Flat(1, 127), Flat(1, 127), Flat(1, 127), Flat() } };
        var n8 = FmNote("x68000", 7, noisePatch, 96, "opm+noise");
        var n1 = FmNote("x68000", 0, noisePatch, 96, "opm+noise");
        Check(PowerAt(n8, 5000, 0.05, 0.4) > 100 * PowerAt(n1, 5000, 0.05, 0.4), "x68000: the noise generator only works on FM 8 (a tone elsewhere)");
        var wx = Consoles.Get("x68000").CreateSong("w");
        wx.Channels[0].Notes.Add(new Note { Step = 0, Length = 2, Pitch = 96, Instrument = wx.FindInstrument("FM Noise Hat")!.Id });
        Check(SynthFeatures.FindWarnings(wx, Consoles.Get("x68000")).Any(w => w.Contains("noise generator")), "x68000: FindWarnings reports noise on FM 1-7");
        var gen4 = new FmPatch { Algorithm = 4, Feedback = 3, Operators = { Flat(1, 30), Flat(1, 0), Flat(2, 34), Flat(1, 6) } };
        Check(FmNote("x68000", 0, gen4, 57, "opm").Length > 0 && SameShape(FmNote("x68000", 0, gen4, 57, "opm"), FmNote("genesis", 0, gen4, 57, "fm")),
            "x68000: an FM patch sounds like the same patch on the Genesis voice (same 8 algorithms)");

        float[] Adpcm(int pitch, int volume)
        {
            var con = Consoles.Get("x68000");
            var s = con.CreateSong("t");
            s.EchoEnabled = false; s.LengthSteps = 16; s.Bpm = 120;
            s.Channels[8].Notes.Add(new Note { Step = 0, Length = 8, Pitch = pitch, Volume = volume, Instrument = s.FindInstrument("ADPCM Tom")!.Id });
            var a = Renderer.Render(s, con);
            var m = new float[a.Length / 2];
            for (int i = 0; i < m.Length; i++) m[i] = (a[2 * i] + a[2 * i + 1]) * 0.5f;
            return m;
        }
        Check(Adpcm(60, 15).AsSpan().SequenceEqual(Adpcm(72, 15)) && Adpcm(56, 15).AsSpan().SequenceEqual(Adpcm(59, 15)) && !Adpcm(60, 15).AsSpan().SequenceEqual(Adpcm(55, 15)),
            "x68000: ADPCM plays at fixed rates (C4 and above identical, 5 semitones lower = the next slower rate)");
        Check(Adpcm(60, 15).AsSpan().SequenceEqual(Adpcm(60, 6)), "x68000: ADPCM has no volume register (note volume is ignored)");

        // hostile patches stay bounded
        var hostile = new FmPatch { Algorithm = 99, Feedback = 99, Noise = true, Operators = { new FmOperator { Multiple = 1e9, Level = -5, Wave = 99, AttackMs = -1, DecayMs = -1, Sustain = double.NaN, ReleaseMs = -1, DetuneCents = 1e12 }, new FmOperator { Level = 999 }, new FmOperator { Multiple = double.NaN, Wave = -4 }, new FmOperator() } };
        bool finite = true;
        foreach (var (id, ch) in new[] { ("smsfm", 0), ("adlib", 0), ("opl3", 0), ("opl3", 8), ("x68000", 7) })
        {
            var x = FmNote(id, ch, hostile, 127);
            if (!x.All(float.IsFinite) || x.Max(v => Math.Abs(v)) > 1) finite = false;
        }
        Check(finite, "yamaha: hostile fm patches render finite and within full scale");
    }

    /// <summary>Same spectrum at the first harmonics within 1 dB (the two consoles have different output filters and gains).</summary>
    static bool SameShape(float[] a, float[] b)
    {
        double f = Music.Freq(57), ra = PowerAt(a, 2 * f, 0.1, 0.45) / PowerAt(a, f, 0.1, 0.45), rb = PowerAt(b, 2 * f, 0.1, 0.45) / PowerAt(b, f, 0.1, 0.45);
        return ra > 0 && rb > 0 && Math.Abs(10 * Math.Log10(ra / rb)) < 1;
    }
}
