using System.Globalization;
using System.Text.Json;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.Cli;

/// <summary>Built-in engine checks ("chiptune-cli selftest"): no test framework needed, exit code 0 = all passed.</summary>
static partial class SelfTest
{
    static int _failed;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
        if (!ok) _failed++;
    }

    public static int Run()
    {
        _failed = 0;
        Sysex();
        Presets();
        Showcase();
        Robustness();
        Machines();
        Shaping();
        MidiFiles();
        MmlTests();
        GameMusic();
        Yamaha();
        Samples();
        Editing();
        Arrange();
        Tracks();
        Console.WriteLine(_failed == 0 ? "selftest passed" : $"selftest: {_failed} check(s) FAILED");
        return _failed == 0 ? 0 : 1;
    }

    static string J(DxPatch p) => JsonSerializer.Serialize(p, ProjectIO.Options);

    /// <summary>A patch with every parameter at a pseudo-random legal value.</summary>
    static DxPatch RandomPatch(Random r)
    {
        var p = new DxPatch
        {
            Algorithm = r.Next(1, 33), Feedback = r.Next(8), OscKeySync = r.Next(2) == 1, Transpose = r.Next(49),
            PitchRates = new[] { r.Next(100), r.Next(100), r.Next(100), r.Next(100) },
            PitchLevels = new[] { r.Next(100), r.Next(100), r.Next(100), r.Next(100) },
            LfoSpeed = r.Next(100), LfoDelay = r.Next(100), LfoPmd = r.Next(100), LfoAmd = r.Next(100),
            LfoSync = r.Next(2) == 1, LfoWave = r.Next(6), PitchModSens = r.Next(8),
        };
        for (int i = 0; i < 6; i++)
            p.Operators.Add(new DxOperator
            {
                Rates = new[] { r.Next(100), r.Next(100), r.Next(100), r.Next(100) },
                Levels = new[] { r.Next(100), r.Next(100), r.Next(100), r.Next(100) },
                OutputLevel = r.Next(100), Mode = r.Next(2), Coarse = r.Next(32), Fine = r.Next(100), Detune = r.Next(15) - 7,
                VelocitySens = r.Next(8), RateScaling = r.Next(8), AmpModSens = r.Next(4),
                BreakPoint = r.Next(100), LeftDepth = r.Next(100), RightDepth = r.Next(100), LeftCurve = r.Next(4), RightCurve = r.Next(4),
            });
        return p;
    }

    static void Sysex()
    {
        // 32 voices: the built-in DX presets, topped up with random patches that exercise every bit field
        var voices = new List<(string name, DxPatch patch)>();
        foreach (var i in Consoles.Get(Consoles.StudioId).CreateSong().Instruments.Where(i => i.Dx != null))
            voices.Add((i.Name.Length > 10 ? i.Name[..10].TrimEnd() : i.Name, i.Dx!));
        var rnd = new Random(12345);
        int presets = voices.Count;
        while (voices.Count < 32) voices.Add(($"RANDOM {voices.Count:00}", RandomPatch(rnd)));
        voices = voices.Take(32).ToList();

        var bulk = DxSysex.EncodeBulk(voices);
        Check(bulk.Length == 4104 && bulk[0] == 0xF0 && bulk[1] == 0x43 && bulk[3] == 9 && bulk[4] == 0x20 && bulk[5] == 0 && bulk[^1] == 0xF7, "sysex: bulk dump is 4104 bytes with the DX7 header");
        var parsed = DxSysex.Parse(bulk, out var warn);
        Check(parsed.Count == 32 && warn.Count == 0, $"sysex: bulk dump parses to 32 voices without warnings ({parsed.Count} voices, {warn.Count} warnings)");
        bool same = parsed.Count == 32;
        for (int i = 0; same && i < 32; i++) same = parsed[i].name == voices[i].name && J(parsed[i].patch) == J(voices[i].patch);
        Check(same, $"sysex: bulk round trip is lossless ({presets} presets + {32 - presets} random patches)");

        bool singles = true;
        foreach (var (name, patch) in voices)
        {
            var one = DxSysex.EncodeSingle(name, patch);
            var back = DxSysex.Parse(one, out var w1);
            singles &= one.Length == 163 && back.Count == 1 && w1.Count == 0 && back[0].name == name && J(back[0].patch) == J(patch);
        }
        Check(singles, "sysex: single-voice round trip is lossless (163 bytes each)");

        var two = bulk.Concat(DxSysex.EncodeSingle("SINGLE", voices[0].patch)).ToArray();
        Check(DxSysex.Parse(two).Count == 33, "sysex: several messages in one file");

        var bad = (byte[])bulk.Clone();
        bad[4102] ^= 0x55;
        var badParsed = DxSysex.Parse(bad, out var badWarn);
        Check(badParsed.Count == 32 && badWarn.Any(w => w.Contains("checksum")), "sysex: wrong checksum warns but still parses");

        var cut = bulk.Take(2000).ToArray();
        var cutParsed = DxSysex.Parse(cut, out var cutWarn);
        Check(cutParsed.Count == 0 && cutWarn.Count > 0, "sysex: truncated file gives a warning, no voices, no exception");
        Check(DxSysex.Parse(new byte[] { 1, 2, 3 }, out var junkWarn).Count == 0 && junkWarn.Count > 0, "sysex: junk data gives a warning");
        Check(DxSysex.Parse(bulk.Skip(6).Take(4096).ToArray()).Count == 32, "sysex: headerless 4096-byte bank is accepted");
    }

    static Song OneNote(Instrument ins, int pitch, int steps)
    {
        var con = Consoles.Get(Consoles.StudioId);
        var s = con.CreateSong("t");
        s.EchoEnabled = false; s.Bpm = 120; s.LengthSteps = steps + 8;
        s.Channels[0].Notes.Add(new Note { Step = 0, Length = steps, Pitch = pitch, Volume = 13, Instrument = s.FindInstrument(ins.Name)!.Id });
        return s;
    }

    static void Presets()
    {
        var con = Consoles.Get(Consoles.StudioId);
        var all = con.CreateSong().Instruments;
        Check(all.Count(i => i.Dx != null) >= 20, $"presets: {all.Count(i => i.Dx != null)} DX presets");
        Check(all.Count(i => i.Filter != null) >= 15, $"presets: {all.Count(i => i.Filter != null)} filter presets");
        Check(all.Select(i => i.Name.ToLowerInvariant()).Distinct().Count() == all.Count, "presets: instrument names are unique");
        Check(all[58].Name == "Shaker" && all[58].Id == 59, "presets: the classic instruments keep ids 1..59");
        var bad = new List<string>();
        foreach (var ins in all.Where(SynthVoice.UsesSynthFeatures))
        {
            var audio = Renderer.Render(OneNote(ins, ins.DefaultNote ?? 60, 8), con, 0, -1, 1.0);
            var (peak, rms) = Renderer.Measure(audio);
            if (!audio.All(float.IsFinite) || peak < 0.01 || peak > 0.6 || (ins.Drum == null && rms < 0.002)) bad.Add(string.Create(CultureInfo.InvariantCulture, $"{ins.Name} (peak {peak:0.000}, rms {rms:0.0000})"));
        }
        Check(bad.Count == 0, "presets: every synth preset sounds (finite, audible, not clipping)" + (bad.Count > 0 ? ": " + string.Join("; ", bad) : ""));
    }

    static void Showcase()
    {
        var con = Consoles.Get(Consoles.StudioId);
        var song = ExampleSongs.CreateShowcase();
        Check(ProjectIO.FindProblem(song) == null && SynthFeatures.FindWarnings(song, con).Count == 0, "showcase: no problems or warnings");
        var a = Renderer.RenderAnalyzed(song, con, 0, -1, 2, out var an);
        var b = Renderer.Render(song, con, 0, -1, 2);
        Check(a.AsSpan().SequenceEqual(b), "showcase: two renders are bit-identical");
        double ceiling = Math.Pow(10, -0.5 / 20);
        Check(an.LimiterMode == "lookahead" && an.Peak <= ceiling + 1e-4 && an.ClippedSamples == 0, string.Create(CultureInfo.InvariantCulture, $"showcase: look-ahead limiter holds the ceiling (peak {an.Peak:0.0000} <= {ceiling:0.0000})"));
        Check(an.AllSamplesFinite && an.Rms > 0.03, string.Create(CultureInfo.InvariantCulture, $"showcase: audible mix (rms {an.Rms:0.000}, {an.Lufs} LUFS)"));
        double speed = an.DurationSeconds * 1000 / Math.Max(1, an.RenderMs);
        Check(speed >= 5, string.Create(CultureInfo.InvariantCulture, $"showcase: renders {speed:0.0}x faster than real time ({an.RenderMs} ms for {an.DurationSeconds:0.0} s)"));
        var json = ProjectIO.ToJson(song);
        var back = Renderer.Render(ProjectIO.FromJson(json), con, 0, -1, 2);
        Check(a.AsSpan().SequenceEqual(back), "showcase: survives a JSON round trip unchanged");
        var part = Renderer.Render(song, con, 200, 264, 0.5);
        Check(part.All(float.IsFinite) && Renderer.Measure(part).Rms > 0.02, "showcase: partial render (steps 200..264) works with automation and effects");
        var loops = Renderer.RenderLoops(song, con, 2, 1);
        Check(loops.All(float.IsFinite) && loops.Length > a.Length, "showcase: renders in a loop");

        // a project without synth features must stay on the classic path
        var classic = Renderer.RenderAnalyzed(ExampleSongs.Create(con), con, 0, -1, 0, out var ca);
        Check(!ca.ExtendedMix && ca.LimiterMode == "tanh" && classic.Length > 0, "classic studio example stays on the classic mix path");
    }

    static void Robustness()
    {
        var con = Consoles.Get(Consoles.StudioId);
        // hostile values everywhere: the render must stay finite and bounded
        var s = con.CreateSong("hostile");
        s.LengthSteps = 32; s.EchoEnabled = false;
        var ins = new Instrument
        {
            Id = 900, Name = "hostile", Wave = "supersaw", SubLevel = 1e9, GlideMs = int.MaxValue,
            Unison = new UnisonSettings { Voices = 99, DetuneCents = 1e12, Spread = -5 },
            Filter = new FilterSettings { Type = "nonsense", CutoffHz = 1e12, Resonance = 1e9, EnvAmount = -1e9, AttackMs = -5, DecayMs = 0, Sustain = 9, ReleaseMs = -1, KeyTrack = 1e6, LfoRateHz = 1e9, LfoDepth = 1e9, Drive = 1e9, VelocityAmount = 1e9 },
        };
        var dx = new Instrument { Id = 901, Name = "hostile dx", Dx = new DxPatch { Algorithm = 999, Feedback = 99, Transpose = -40, LfoSpeed = 9999, LfoPmd = 9999, LfoAmd = 9999, PitchModSens = 99, PitchRates = new[] { -1 }, PitchLevels = new[] { 500, -3 } } };
        for (int i = 0; i < 6; i++)
            dx.Dx.Operators.Add(new DxOperator { OutputLevel = 999, Coarse = 999, Fine = -5, Detune = 99, Rates = new[] { 999, -1 }, Levels = null!, VelocitySens = 99, RateScaling = 99, AmpModSens = 99, BreakPoint = -9, LeftDepth = 999, RightDepth = 999, LeftCurve = 9, RightCurve = -2, Mode = i % 2 });
        s.Instruments.Add(ins); s.Instruments.Add(dx);
        for (int i = 0; i < 8; i++)
        {
            s.Channels[0].Notes.Add(new Note { Step = i * 4, Length = 4, Pitch = 30 + i * 12, Volume = 99, Instrument = 900, Velocity = 9999, Pan = 1e9 });
            s.Channels[1].Notes.Add(new Note { Step = i * 4, Length = 6, Pitch = 127 - i * 15, Volume = 15, Instrument = 901, Velocity = -5 });
        }
        s.Channels[0].ReverbSend = 99; s.Channels[0].DelaySend = 99; s.Channels[0].ChorusSend = 99;
        s.Channels[0].Duck = new DuckSettings { Source = 1, Depth = 1e9, AttackMs = -1, ReleaseMs = 0 };
        s.Channels[1].Duck = new DuckSettings { Source = 777 };
        s.Channels[0].Eq = new ChannelEq { LowCutHz = 1e9, HighCutHz = 0.0001, LowShelfDb = 1e9, HighShelfDb = -1e9, LowShelfHz = -5, HighShelfHz = 1e9 };
        s.Channels[0].Automation = new List<AutomationLane>
        {
            new() { Param = "cutoff", Curve = "weird", Points = { new() { Step = 0, Value = -1e9 }, new() { Step = 16, Value = 1e9 }, new() { Step = 16, Value = -1e9 } } },
            new() { Param = "resonance", Points = { new() { Step = 5, Value = 1e9 } } },
            new() { Param = "pitchBend", Points = { new() { Step = 0, Value = -1e9 }, new() { Step = 31, Value = 1e9 } } },
            new() { Param = "volume", Points = { new() { Step = 3, Value = 1e9 } } },
            new() { Param = "pan", Curve = "step", Points = { new() { Step = 9, Value = -1e9 }, new() { Step = 2, Value = 1e9 } } },
            new() { Param = "no such param", Points = { new() { Step = 0, Value = 1 } } },
        };
        s.Fx = new SongFx
        {
            Reverb = new ReverbSettings { Size = 1e9, DecaySeconds = 1e9, Damping = -4, PreDelayMs = 1e9, LowCutHz = 1e9, Level = 1e9 },
            Delay = new DelaySettings { TimeSteps = 1e9, Feedback = 1e9, HighCutHz = 1e12, LowCutHz = 1e9, Level = 1e9 },
            Chorus = new ChorusSettings { RateHz = 1e9, DepthMs = 1e9, Voices = 99, Level = 1e9 },
            Compressor = new CompressorSettings { ThresholdDb = -1e9, Ratio = 1e9, AttackMs = 0, ReleaseMs = 0, MakeupDb = 1e9 },
            Limiter = new LimiterSettings { CeilingDb = 1e9, ReleaseMs = 0 },
        };
        s.Automation = new List<AutomationLane> { new() { Param = "fx.delay.feedback", Points = { new() { Step = 0, Value = 1e9 } } }, new() { Param = "master.volume", Points = { new() { Step = 0, Value = 1e9 } } } };
        Check(ProjectIO.FindProblem(s) == null, "robustness: hostile project passes the structural check (values get clamped, not rejected)");
        var warnings = SynthFeatures.FindWarnings(s, con);
        Check(warnings.Count >= 4, $"robustness: FindWarnings reports the ignored / clamped items ({warnings.Count})");
        var audio = Renderer.Render(s, con, 0, -1, 2);
        var (peak, _) = Renderer.Measure(audio);
        Check(audio.All(float.IsFinite) && peak <= 1.0, string.Create(CultureInfo.InvariantCulture, $"robustness: hostile project renders finite and within full scale (peak {peak:0.000})"));

        // same project without the limiter: the soft clipper still bounds it
        s.Fx.Limiter = null;
        audio = Renderer.Render(s, con, 0, -1, 1);
        Check(audio.All(float.IsFinite) && Renderer.Measure(audio).Peak <= 1.0, "robustness: without the limiter the soft clipper bounds the mix");

        // structural problems are reported, not thrown
        var broken = con.CreateSong("broken");
        broken.Channels[0].Automation = new List<AutomationLane> { new() { Param = "volume", Points = null! } };
        Check(ProjectIO.FindProblem(broken) != null, "robustness: FindProblem reports a null automation point list");
        broken = con.CreateSong("broken");
        broken.Instruments.Add(new Instrument { Id = 999, Name = "x", Dx = new DxPatch { Operators = null! } });
        Check(ProjectIO.FindProblem(broken) != null, "robustness: FindProblem reports null dx.operators");

        // effects and synth fields on an authentic console: effects work, per-voice features are ignored with a warning
        var nes = Consoles.Get("nes");
        var ns = ExampleSongs.Create(nes);
        ns.Fx = new SongFx { Reverb = new ReverbSettings(), Limiter = new LimiterSettings() };
        ns.Channels[0].ReverbSend = 0.4;
        ns.Instruments[0].Filter = new FilterSettings();
        var na = Renderer.RenderAnalyzed(ns, nes, 0, -1, 1, out var nan);
        Check(na.All(float.IsFinite) && nan.ExtendedMix && nan.StereoWidth > 0 && nan.Warnings.Any(w => w.Contains("ignored")), "authentic console: song effects work, instrument.filter is ignored with a warning");
    }
}
