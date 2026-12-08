using System.Globalization;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.Cli;

// Checks of the analog-style multi-oscillator voice and the drum machines.
static partial class SelfTest
{
    static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    /// <summary>Song with one custom instrument (id 900) on track 0.</summary>
    static Song Custom(Instrument ins, params (int step, int length, int pitch)[] notes)
    {
        var con = Consoles.Get(Consoles.StudioId);
        var s = con.CreateSong("t");
        s.EchoEnabled = false; s.Bpm = 120; s.LengthSteps = 16; s.Channels[0].Pan = 0;
        ins.Id = 900;
        s.Instruments.Add(ins);
        foreach (var (step, length, pitch) in notes)
            s.Channels[0].Notes.Add(new Note { Step = step, Length = length, Pitch = pitch, Volume = 15, Instrument = 900 });
        return s;
    }

    static float[] Mono(Song s, double tail = 0)
    {
        var a = Renderer.Render(s, Consoles.Get(Consoles.StudioId), 0, -1, tail);
        var m = new float[a.Length / 2];
        for (int i = 0; i < m.Length; i++) m[i] = (a[2 * i] + a[2 * i + 1]) * 0.5f;
        return m;
    }

    /// <summary>Signal power at one frequency (Goertzel) over [from, to) seconds.</summary>
    static double PowerAt(float[] x, double hz, double from, double to)
    {
        int a = (int)(from * Renderer.SampleRate), b = Math.Min(x.Length, (int)(to * Renderer.SampleRate));
        double w = 2 * Math.PI * hz / Renderer.SampleRate, c = 2 * Math.Cos(w), s1 = 0, s2 = 0;
        for (int i = a; i < b; i++)
        {
            double win = 0.5 - 0.5 * Math.Cos(2 * Math.PI * (i - a) / (b - a - 1));
            double s0 = x[i] * win + c * s1 - s2;
            s2 = s1; s1 = s0;
        }
        return (s1 * s1 + s2 * s2 - c * s1 * s2) / Math.Max(1, b - a);
    }

    static double Rms(float[] x, double from, double to)
    {
        int a = (int)(from * Renderer.SampleRate), b = Math.Min(x.Length, (int)(to * Renderer.SampleRate));
        double sum = 0;
        for (int i = a; i < b; i++) sum += (double)x[i] * x[i];
        return Math.Sqrt(sum / Math.Max(1, b - a));
    }

    static Instrument DrumIns(string type, string style, Action<DrumPatch>? f = null)
    {
        var d = new DrumPatch { Type = type, Style = style };
        f?.Invoke(d);
        return new Instrument { Name = "probe drum", For = "synth", DefaultNote = 60, Drum = d };
    }

    static void Machines()
    {
        var con = Consoles.Get(Consoles.StudioId);
        var all = con.CreateSong().Instruments;
        int drums = all.Count(i => i.Drum != null), analogs = all.Count(i => i.Analog != null);
        Check(drums >= 24 && analogs >= 12, $"machines: {drums} drum-machine presets, {analogs} multi-oscillator presets");
        Check(all[102].Name == "Soft Keys" && all[102].Id == 103, "machines: the 1.4 instruments keep ids 1..103");
        foreach (string kit in new[] { "808", "909" })
            foreach (string piece in new[] { "Kick", "Snare", "Clap", "Rim", "Hat", "Open Hat", "Tom Low", "Tom Mid", "Tom Hi", "Crash" })
                if (all.All(i => i.Name != $"{kit} {piece}")) Check(false, $"machines: preset '{kit} {piece}' is missing");

        // every drum type in both styles: finite, audible, balanced against the other drums, and it rings out
        var bad = new List<string>();
        foreach (string style in SynthFeatures.DrumStyles)
            foreach (string type in SynthFeatures.DrumTypes)
            {
                var x = Mono(Custom(DrumIns(type, style), (0, 1, 60)), 6);
                double peak = x.Max(v => Math.Abs(v)), tailRms = Rms(x, 6.0, 6.5);
                if (!x.All(float.IsFinite) || peak < 0.04 || peak > 0.22 || tailRms > 1e-5)
                    bad.Add(F($"{style} {type} (peak {peak:0.000}, tail {tailRms:0.0e0})"));
            }
        Check(bad.Count == 0, $"machines: all {SynthFeatures.DrumTypes.Length} drum types x 2 styles sound, are balanced and ring out" + (bad.Count > 0 ? ": " + string.Join("; ", bad) : ""));

        // tune: an octave up doubles the kick's pitch; a note above defaultNote does the same
        double f0 = 49;
        var k0 = Mono(Custom(DrumIns("kick", "808", d => d.Decay = 0.9), (0, 1, 60)), 1);
        var k12 = Mono(Custom(DrumIns("kick", "808", d => { d.Decay = 0.9; d.Tune = 12; }), (0, 1, 60)), 1);
        var kNote = Mono(Custom(DrumIns("kick", "808", d => d.Decay = 0.9), (0, 1, 72)), 1);
        double lo0 = PowerAt(k0, f0, 0.15, 0.6), hi0 = PowerAt(k0, 2 * f0, 0.15, 0.6), lo12 = PowerAt(k12, f0, 0.15, 0.6), hi12 = PowerAt(k12, 2 * f0, 0.15, 0.6);
        Check(lo0 > 20 * hi0 && hi12 > 20 * lo12, F($"machines: kick tune +12 moves the fundamental from {f0:0} Hz to {2 * f0:0} Hz"));
        Check(k12.AsSpan().SequenceEqual(kNote), "machines: a note 12 semitones above defaultNote equals tune +12");

        // decay: longer decay rings longer; snap: more snap = more snare noise
        var sShort = Mono(Custom(DrumIns("snare", "808", d => d.Decay = 0.1), (0, 1, 60)), 1);
        var sLong = Mono(Custom(DrumIns("snare", "808", d => d.Decay = 0.9), (0, 1, 60)), 1);
        Check(Rms(sLong, 0.25, 0.5) > 8 * Rms(sShort, 0.25, 0.5), "machines: snare decay 0.9 rings longer than decay 0.1");
        var sDry = Mono(Custom(DrumIns("snare", "909", d => d.Snap = 0), (0, 1, 60)), 1);
        var sWet = Mono(Custom(DrumIns("snare", "909", d => d.Snap = 1), (0, 1, 60)), 1);
        Check(PowerAt(sWet, 6000, 0, 0.1) > 4 * PowerAt(sDry, 6000, 0, 0.1), "machines: snare snap adds high-frequency noise");

        // accent: the note volume scales the hit
        var loud = Custom(DrumIns("kick", "909"), (0, 1, 60));
        var soft = Custom(DrumIns("kick", "909"), (0, 1, 60));
        soft.Channels[0].Notes[0].Volume = 7;
        double ratio = Mono(soft, 1).Max(v => Math.Abs(v)) / Mono(loud, 1).Max(v => Math.Abs(v));
        Check(ratio > 0.35 && ratio < 0.6, F($"machines: note volume 7 of 15 gives {ratio:0.00} of the level"));

        // choke: a closed hat cuts the open hat of the same group, and only then
        Song Hats(int group)
        {
            var s = Custom(DrumIns("openhat", "808", d => { d.Decay = 1; d.ChokeGroup = group; }), (0, 1, 60));
            var closed = DrumIns("hat", "808", d => { d.Decay = 0; d.ChokeGroup = group; });
            closed.Id = 901; closed.Name = "probe hat";
            s.Instruments.Add(closed);
            s.Channels[0].Notes.Add(new Note { Step = 2, Length = 1, Pitch = 61, Volume = 15, Instrument = 901 });
            return s;
        }
        double ring = Rms(Mono(Hats(0), 1), 0.4, 0.6), choked = Rms(Mono(Hats(1), 1), 0.4, 0.6);
        Check(ring > 1e-3 && choked < ring * 0.05, F($"machines: the closed hat chokes the open hat (rms {ring:0.0000} -> {choked:0.00000})"));

        // analog: hard sync locks osc 2 to the pitch of osc 1
        Instrument Synced(bool sync) => new()
        {
            Name = "probe sync", For = "synth",
            Analog = new AnalogPatch { Sync = sync, Oscillators = { new AnalogOsc { Level = 0 }, new AnalogOsc { Semitones = 7 } } },
        };
        double a3 = Music.Freq(57), e4 = Music.Freq(64);
        var free = Mono(Custom(Synced(false), (0, 8, 57)));
        var sync = Mono(Custom(Synced(true), (0, 8, 57)));
        double freeE = PowerAt(free, e4, 0.1, 0.9), syncE = PowerAt(sync, e4, 0.1, 0.9), syncA = PowerAt(sync, a3, 0.1, 0.9);
        Check(freeE > 100 * syncE && syncA > 20 * syncE, "machines: hard sync replaces the fifth (E4) with harmonics of the root (A3)");
        // band-limited sync: little energy between the harmonics high up, where a naive reset would alias
        double harm = 0, between = 0;
        // (a harmonic k of the root above half the sample rate folds back to sampleRate - k * root)
        for (int h = 30; h < 59; h++) harm += PowerAt(sync, a3 * h, 0.1, 0.9);
        for (int k = 142; k <= 170; k++) between += PowerAt(sync, Renderer.SampleRate - a3 * k, 0.1, 0.9);
        Check(between < harm * 0.03, F($"machines: sync aliasing is {10 * Math.Log10(between / harm):0} dB below the upper harmonics"));

        // analog: oscillator tuning, ring modulation, noise, pitch envelope
        var fifth = Mono(Custom(new Instrument { Name = "p", For = "synth", Analog = new AnalogPatch { Oscillators = { new AnalogOsc { Wave = "sine" }, new AnalogOsc { Wave = "sine", Semitones = 7 } } } }, (0, 8, 57)));
        Check(PowerAt(fifth, a3, 0.1, 0.9) > 1e-5 && PowerAt(fifth, e4, 0.1, 0.9) > 1e-5, "machines: two oscillators sound a fifth apart");
        var ringMod = Mono(Custom(new Instrument { Name = "p", For = "synth", Analog = new AnalogPatch { RingLevel = 1, Oscillators = { new AnalogOsc { Wave = "sine", Level = 0 }, new AnalogOsc { Wave = "sine", Octave = 1, Level = 0 } } } }, (0, 8, 57)));
        Check(PowerAt(ringMod, 3 * a3, 0.1, 0.9) > 50 * PowerAt(ringMod, 2 * a3, 0.1, 0.9) && PowerAt(ringMod, a3, 0.1, 0.9) > 50 * PowerAt(ringMod, 2 * a3, 0.1, 0.9),
            "machines: ring modulation gives sum and difference tones (f and 3f for an octave), not the inputs");
        var noisy = Mono(Custom(new Instrument { Name = "p", For = "synth", Analog = new AnalogPatch { NoiseLevel = 1, Oscillators = { new AnalogOsc { Wave = "sine", Level = 0 } } } }, (0, 8, 57)));
        Check(Rms(noisy, 0.1, 0.9) > 0.02 && PowerAt(noisy, 5000, 0.1, 0.9) > 1e-9, "machines: the noise source is audible on its own");
        var swept = Mono(Custom(new Instrument { Name = "p", For = "synth", Analog = new AnalogPatch { PitchEnvAmount = 12, PitchEnvDecayMs = 100, Oscillators = { new AnalogOsc { Wave = "sine" } } } }, (0, 8, 57)));
        Check(PowerAt(swept, 1.7 * a3, 0, 0.05) > 20 * PowerAt(swept, 1.7 * a3, 0.6, 0.9) && PowerAt(swept, a3, 0.6, 0.9) > 1e-5, "machines: the pitch envelope starts high and settles on the note");

        // analog: unison spreads to stereo; drift is deterministic; JSON round trip
        var pad = all.First(i => i.Name == "Drift Pad");
        var padSong = OneNote(pad, 60, 8);
        var st = Renderer.Render(padSong, con, 0, -1, 1);
        bool wide = false;
        for (int i = 0; i < st.Length; i += 2) if (Math.Abs(st[i] - st[i + 1]) > 1e-4) { wide = true; break; }
        Check(wide, "machines: an analog patch with unison is stereo");
        Check(st.AsSpan().SequenceEqual(Renderer.Render(padSong, con, 0, -1, 1)), "machines: drift and noise are deterministic (two renders are identical)");
        var kitSong = con.CreateSong("kit");
        kitSong.EchoEnabled = false;
        int step = 0;
        foreach (var ins in all.Where(i => i.Drum != null || i.Analog != null))
            kitSong.Channels[step % 3].Notes.Add(new Note { Step = step++ * 2, Length = 2, Pitch = ins.DefaultNote ?? 60, Volume = 13, Instrument = ins.Id });
        kitSong.LengthSteps = step * 2 + 8;
        var before = Renderer.Render(kitSong, con, 0, -1, 1);
        var json = ProjectIO.ToJson(kitSong);
        Check(json.Contains("\"drum\"") && json.Contains("\"analog\"") && before.AsSpan().SequenceEqual(Renderer.Render(ProjectIO.FromJson(json), con, 0, -1, 1)),
            "machines: analog and drum patches survive a JSON round trip unchanged");
        Check(SynthFeatures.FindWarnings(kitSong, con).Count == 0, "machines: the presets raise no warnings");

        // hostile values: bounded and reported
        var h1 = new Instrument
        {
            Name = "hostile analog", For = "synth", PwmDepth = 1e9, PwmRate = 1e9,
            Unison = new UnisonSettings { Voices = 99, DetuneCents = 1e9, Spread = 1e9 },
            Analog = new AnalogPatch
            {
                Sync = true, RingLevel = 1e9, NoiseLevel = -1e9, PitchEnvAmount = 1e9, PitchEnvDecayMs = -5, PitchEnvTarget = "nowhere", Drift = 1e9,
                Oscillators = { new AnalogOsc { Wave = "nonsense", Octave = 99, Semitones = 999, Cents = 1e9, Level = 1e9, PulseWidth = -4 }, null!, new AnalogOsc { Wave = "pulse", Octave = -99, Level = double.NaN }, new AnalogOsc() },
            },
        };
        var hs = Custom(h1, (0, 4, 20), (4, 4, 60), (8, 4, 127));
        var h2 = new Instrument { Id = 901, Name = "hostile drum", For = "synth", Drum = new DrumPatch { Type = "nonsense", Style = "1234", Tune = 1e9, Decay = 1e9, Tone = -1e9, Snap = double.NaN, Drive = 1e9, ChokeGroup = 999 } };
        hs.Instruments.Add(h2);
        foreach (string type in SynthFeatures.DrumTypes)
        {
            var hd = new Instrument { Id = 910 + hs.Instruments.Count, Name = "hostile " + type, For = "synth", DefaultNote = 0, Drum = new DrumPatch { Type = type, Style = "909", Tune = -1e9, Decay = -1, Tone = 9, Snap = 9, Drive = 9 } };
            hs.Instruments.Add(hd);
            hs.Channels[1].Notes.Add(new Note { Step = hs.Channels[1].Notes.Count, Length = 1, Pitch = 127, Volume = 15, Instrument = hd.Id });
        }
        hs.Channels[2].Notes.Add(new Note { Step = 0, Length = 1, Pitch = 0, Volume = 99, Instrument = 901 });
        var ha = Renderer.Render(hs, con, 0, -1, 2);
        var hw = SynthFeatures.FindWarnings(hs, con);
        Check(ProjectIO.FindProblem(hs) == null && ha.All(float.IsFinite) && Renderer.Measure(ha).Peak <= 1.0, "machines: hostile analog / drum values render finite and within full scale");
        Check(hw.Any(w => w.Contains("drum.type")) && hw.Any(w => w.Contains("drum.style")) && hw.Any(w => w.Contains("unknown wave")) && hw.Any(w => w.Contains("pitchEnvTarget")),
            $"machines: FindWarnings reports the unknown names ({hw.Count})");
        var nes = Consoles.Get("nes");
        var ns = ExampleSongs.Create(nes);
        ns.Instruments[0].Drum = new DrumPatch();
        Check(SynthFeatures.FindWarnings(ns, nes).Any(w => w.Contains("drum") && w.Contains("ignored")), "machines: drum patches on an authentic console are ignored with a warning");
    }
}
