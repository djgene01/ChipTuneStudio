using System.Text;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.Cli;

// Checks of embedded user samples: WAV reader, SoundFont reader, playback pitch / loop, the sample consoles, hostile data.
static partial class SelfTest
{
    static float[] Sine(double hz, int rate, int frames, double amp = 0.8)
    {
        var x = new float[frames];
        for (int i = 0; i < frames; i++) x[i] = (float)(amp * Math.Sin(2 * Math.PI * hz * i / rate));
        return x;
    }

    /// <summary>Build a WAV file in memory. format 1 = PCM, 3 = float; extensible wraps the format in WAVE_FORMAT_EXTENSIBLE.</summary>
    internal static byte[] MakeWav(float[] mono, int rate, int bits = 16, int channels = 1, bool isFloat = false, (int start, int end)? loop = null, int root = -1, bool extensible = false)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        int bytesPer = bits / 8, frame = bytesPer * channels;
        void Tag(string t) => w.Write(Encoding.ASCII.GetBytes(t));
        Tag("RIFF"); w.Write(0); Tag("WAVE");
        Tag("fmt "); w.Write(extensible ? 40 : 16);
        w.Write((short)(extensible ? -2 : isFloat ? 3 : 1)); w.Write((short)channels); w.Write(rate); w.Write(rate * frame); w.Write((short)frame); w.Write((short)bits);
        if (extensible) { w.Write((short)22); w.Write((short)bits); w.Write(0); w.Write((short)(isFloat ? 3 : 1)); w.Write(new byte[14]); }
        Tag("LIST"); w.Write(5); w.Write(new byte[6]); // an odd-sized chunk the reader must skip (with its pad byte)
        if (loop != null || root >= 0)
        {
            Tag("smpl"); w.Write(36 + (loop != null ? 24 : 0));
            w.Write(0); w.Write(0); w.Write(0); w.Write(root >= 0 ? root : 60); w.Write(0); w.Write(0); w.Write(0); w.Write(loop != null ? 1 : 0); w.Write(0);
            if (loop is { } lp) { w.Write(0); w.Write(0); w.Write(lp.start); w.Write(lp.end - 1); w.Write(0); w.Write(0); }
        }
        Tag("data"); w.Write(mono.Length * frame);
        foreach (float v in mono)
            for (int c = 0; c < channels; c++)
            {
                // stereo test data: left = signal, right = half level (so the mono mix is 0.75 of it)
                double s = c == 0 ? v : v * 0.5;
                if (isFloat) { if (bits == 32) w.Write((float)s); else w.Write(s); }
                else if (bits == 8) w.Write((byte)Math.Clamp(Math.Round(s * 127 + 128), 0, 255));
                else if (bits == 16) w.Write((short)Math.Round(s * 32767));
                else if (bits == 24) { int q = (int)Math.Round(s * 8388607); w.Write((byte)q); w.Write((byte)(q >> 8)); w.Write((byte)(q >> 16)); }
                else w.Write((int)Math.Round(s * 2147483647));
            }
        var bytes = ms.ToArray();
        BitConverter.GetBytes(bytes.Length - 8).CopyTo(bytes, 4);
        return bytes;
    }

    /// <summary>Build a small but valid SoundFont: "Test Tone" (bank 0, program 5; two looped key zones) and "Test Kit" (bank 128; keys 36, 38, 42).</summary>
    internal static byte[] MakeSf2(bool sf3Flag = false)
    {
        var smpl = new List<short>();
        var shdr = new MemoryStream();
        var sw = new BinaryWriter(shdr);
        void Name(BinaryWriter bw, string s, int len = 20) { var b = new byte[len]; Encoding.ASCII.GetBytes(s).CopyTo(b, 0); bw.Write(b); }
        void AddSample(string name, float[] data, int rate, int pitch, bool loop)
        {
            int start = smpl.Count;
            foreach (float v in data) smpl.Add((short)Math.Round(v * 32767));
            int end = smpl.Count;
            for (int i = 0; i < 46; i++) smpl.Add(0);
            Name(sw, name); sw.Write(start); sw.Write(end); sw.Write(loop ? start : start + 8); sw.Write(loop ? end : end - 8);
            sw.Write(rate); sw.Write((byte)pitch); sw.Write((sbyte)0); sw.Write((short)0); sw.Write((short)(sf3Flag ? 0x11 : 1));
        }
        AddSample("A440", Sine(440, 22050, 2205), 22050, 69, true);
        AddSample("A880", Sine(880, 44100, 4410), 44100, 81, true);
        for (int d = 0; d < 3; d++)
        {
            var hit = Sine(120 + d * 400, 22050, 2000);
            for (int i = 0; i < hit.Length; i++) hit[i] *= (float)Math.Exp(-i / 400.0);
            AddSample("Drum" + d, hit, 22050, 60, false);
        }
        Name(sw, "EOS"); sw.Write(new byte[26]);

        var igen = new List<(int op, int amt)>();
        var ibag = new List<int>();
        int Range(int lo, int hi) => lo | hi << 8;
        ibag.Add(igen.Count); // Tone zone 1: keys 0..72, 50 ms attack, 0.5 s decay, sustain -20 dB
        igen.AddRange(new[] { (43, Range(0, 72)), (34, unchecked((ushort)(short)-5186)), (36, unchecked((ushort)(short)-1200)), (37, 200), (54, 1), (53, 0) });
        ibag.Add(igen.Count); // Tone zone 2: keys 73..127
        igen.AddRange(new[] { (43, Range(73, 127)), (54, 1), (53, 1) });
        int kitBag = ibag.Count;
        int[] keys = { 36, 38, 42 };
        for (int d = 0; d < 3; d++) { ibag.Add(igen.Count); igen.AddRange(new[] { (43, Range(keys[d], keys[d])), (58, keys[d]), (53, 2 + d) }); }
        ibag.Add(igen.Count);
        igen.Add((0, 0));

        byte[] Chunk(string id, byte[] body)
        {
            var m = new MemoryStream();
            var bw = new BinaryWriter(m);
            bw.Write(Encoding.ASCII.GetBytes(id)); bw.Write(body.Length); bw.Write(body);
            if ((body.Length & 1) == 1) bw.Write((byte)0);
            return m.ToArray();
        }
        byte[] List(string kind, params byte[][] chunks) => Chunk("LIST", Encoding.ASCII.GetBytes(kind).Concat(chunks.SelectMany(c => c)).ToArray());
        byte[] Bytes(Action<BinaryWriter> f) { var m = new MemoryStream(); f(new BinaryWriter(m)); return m.ToArray(); }

        var info = List("INFO", Chunk("ifil", Bytes(bw => { bw.Write((short)2); bw.Write((short)1); })), Chunk("isng", Encoding.ASCII.GetBytes("EMU8000\0")), Chunk("INAM", Encoding.ASCII.GetBytes("SelfTest Font\0")));
        var sdta = List("sdta", Chunk("smpl", smpl.SelectMany(s => BitConverter.GetBytes(s)).ToArray()));
        var pdta = List("pdta",
            Chunk("phdr", Bytes(bw =>
            {
                Name(bw, "Test Tone"); bw.Write((short)5); bw.Write((short)0); bw.Write((short)0); bw.Write(new byte[12]);
                Name(bw, "Test Kit"); bw.Write((short)0); bw.Write((short)128); bw.Write((short)1); bw.Write(new byte[12]);
                Name(bw, "EOP"); bw.Write((short)0); bw.Write((short)0); bw.Write((short)2); bw.Write(new byte[12]);
            })),
            Chunk("pbag", Bytes(bw => { for (int i = 0; i < 3; i++) { bw.Write((short)i); bw.Write((short)0); } })),
            Chunk("pmod", new byte[10]),
            Chunk("pgen", Bytes(bw => { bw.Write((short)41); bw.Write((short)0); bw.Write((short)41); bw.Write((short)1); bw.Write(0); })),
            Chunk("inst", Bytes(bw => { Name(bw, "Tone"); bw.Write((short)0); Name(bw, "Kit"); bw.Write((short)kitBag); Name(bw, "EOI"); bw.Write((short)(ibag.Count - 1)); })),
            Chunk("ibag", Bytes(bw => { foreach (int g in ibag) { bw.Write((short)g); bw.Write((short)0); } })),
            Chunk("imod", new byte[10]),
            Chunk("igen", Bytes(bw => { foreach (var (op, amt) in igen) { bw.Write((short)op); bw.Write((ushort)amt); } })),
            Chunk("shdr", shdr.ToArray()));
        var body = Encoding.ASCII.GetBytes("sfbk").Concat(info).Concat(sdta).Concat(pdta).ToArray();
        return Chunk("RIFF", body);
    }

    /// <summary>"selftest --fixtures dir": write the test WAV / SoundFont files (for trying the importers by hand).</summary>
    public static int WriteFixtures(string dir)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "selftest.sf2"), MakeSf2());
        File.WriteAllBytes(Path.Combine(dir, "tone-a4-loop.wav"), MakeWav(Sine(440, 22050, 2205), 22050, loop: (0, 2205), root: 69));
        File.WriteAllBytes(Path.Combine(dir, "stereo-24bit-48k.wav"), MakeWav(Sine(220, 48000, 24000), 48000, 24, 2));
        File.WriteAllBytes(Path.Combine(dir, "full-band.mid"), MakeBigMidi(out _));
        File.WriteAllBytes(Path.Combine(dir, "selftest.nsf"), BuildTestNsf());
        File.WriteAllBytes(Path.Combine(dir, "selftest.spc"), BuildTestSpc());
        File.WriteAllBytes(Path.Combine(dir, "selftest.vgm"), BuildTestVgm());
        Console.WriteLine("Wrote selftest.sf2, tone-a4-loop.wav, stereo-24bit-48k.wav, full-band.mid, selftest.nsf / .spc / .vgm -> " + Path.GetFullPath(dir));
        return 0;
    }

    static Instrument SampleIns(float[] mono, int rate, int root, bool loop, string kind = "synth") => new()
    {
        Name = "probe sample", For = kind, ReleaseMs = 30,
        Sample = WavReader.ToSample(mono, rate, "probe", root, loop ? 0 : -1, 0, normalize: false, trim: false),
    };

    static void Samples()
    {
        var con = Consoles.Get(Consoles.StudioId);

        // WAV reader: every supported format decodes to the same signal
        var sig = Sine(441, 22050, 2000);
        var bad = new List<string>();
        foreach (var (bits, isFloat, ch, ext) in new[] { (8, false, 1, false), (16, false, 1, false), (24, false, 1, false), (32, false, 1, false), (32, true, 1, false), (64, true, 1, false), (16, false, 2, false), (24, false, 2, true), (32, true, 2, true) })
        {
            try
            {
                var wav = WavReader.Read(MakeWav(sig, 22050, bits, ch, isFloat, extensible: ext));
                double scale = ch == 2 ? 0.75 : 1, err = 0;
                for (int i = 0; i < sig.Length; i++) err = Math.Max(err, Math.Abs(wav.Mono[i] - sig[i] * scale));
                if (wav.Mono.Length != sig.Length || wav.Rate != 22050 || wav.Channels != ch || err > (bits == 8 ? 0.01 : 1e-4)) bad.Add($"{bits}-bit{(isFloat ? " float" : "")} x{ch} (error {err:0.0000})");
            }
            catch (InvalidDataException e) { bad.Add($"{bits}-bit x{ch}: {e.Message}"); }
        }
        Check(bad.Count == 0, "samples: WAV reader decodes 8/16/24/32-bit PCM, 32/64-bit float, stereo and extensible files" + (bad.Count > 0 ? ": " + string.Join("; ", bad) : ""));
        var looped = WavReader.Read(MakeWav(sig, 22050, loop: (100, 1900), root: 69));
        Check(looped.LoopStart == 100 && looped.LoopEnd == 1900 && looped.RootNote == 69, "samples: WAV 'smpl' chunk gives loop points and root key");
        var notes = new List<string>();
        var imp = WavReader.Import(MakeWav(sig, 22050, loop: (100, 1900), root: 69), "x.wav", null, notes);
        Check(imp.LoopStart == 100 && imp.LoopEnd == 0 && imp.RootNote == 69 && imp.Frames == 1900 && imp.Rate == 22050, "samples: import keeps the file's loop and root (data after the loop is dropped)");
        var silent = sig.Concat(new float[22050]).ToArray();
        var trimmed = WavReader.Import(MakeWav(silent, 22050), "x.wav", null, notes);
        Check(trimmed.LoopStart == -1 && trimmed.Frames < 2000 + 400 && notes.Any(n => n.Contains("trimmed")), "samples: trailing silence of a one-shot is trimmed");
        var hi = WavReader.Import(MakeWav(Sine(1000, 96000, 9600), 96000), "x.wav", null, notes);
        Check(hi.Rate == 44100 && Math.Abs(hi.Frames - 4410) <= 2 && notes.Any(n => n.Contains("resampled")), "samples: a 96 kHz file is resampled to 44.1 kHz");
        var longOne = WavReader.ToSample(Sine(200, 44100, SampleData.MaxFrames + 5000), 44100, "long", 60, 0, 0, false, false, notes);
        Check(longOne.Frames == SampleData.MaxFrames && notes.Any(n => n.Contains("cut to")), "samples: an over-long sample is cut to the limit");
        string[] wrong = { "not a wav at all", "RIFF\0\0\0\0WAVE" };
        bool rejects = wrong.All(t => { try { WavReader.Read(Encoding.Latin1.GetBytes(t)); return false; } catch (InvalidDataException) { return true; } });
        var mp3ish = MakeWav(sig, 22050); mp3ish[20] = 0x55;
        try { WavReader.Read(mp3ish); rejects = false; } catch (InvalidDataException e) { rejects &= e.Message.Contains("compressed"); }
        Check(rejects, "samples: non-WAV and compressed files are rejected with a message");

        // pitch: the root note plays the recorded pitch, an octave up doubles it - for 22.05 kHz and 44.1 kHz data
        foreach (int rate in new[] { 22050, 44100 })
        {
            var ins = SampleIns(Sine(440, rate, rate / 10), rate, 69, true);
            var a = Mono(Custom(ins, (0, 8, 69)));
            var b = Mono(Custom(SampleIns(Sine(440, rate, rate / 10), rate, 69, true), (0, 8, 81)));
            Check(PowerAt(a, 440, 0.1, 0.9) > 100 * PowerAt(a, 880, 0.1, 0.9) && PowerAt(b, 880, 0.1, 0.9) > 100 * PowerAt(b, 440, 0.1, 0.9) && PowerAt(a, 440, 0.1, 0.9) > 1e-5,
                $"samples: a {rate} Hz sample with rootNote 69 plays 440 Hz at A4 and 880 Hz at A5");
        }
        var tuned = SampleIns(Sine(440, 44100, 4410), 44100, 69, true);
        tuned.Sample!.FineTuneCents = 1200;
        var t12 = Mono(Custom(tuned, (0, 8, 69)));
        Check(PowerAt(t12, 880, 0.1, 0.9) > 100 * PowerAt(t12, 440, 0.1, 0.9), "samples: fineTuneCents +1200 raises the pitch an octave");

        // loop sustains for the whole note, a one-shot ends on its own; loopEnd shortens the loop
        var oneShot = Mono(Custom(SampleIns(Sine(440, 44100, 4410), 44100, 69, false), (0, 8, 69)));
        var sustained = Mono(Custom(SampleIns(Sine(440, 44100, 4410), 44100, 69, true), (0, 8, 69)));
        Check(Rms(sustained, 0.6, 0.9) > 0.02 && Rms(oneShot, 0.3, 0.9) < 1e-6 && Rms(oneShot, 0, 0.09) > 0.02, "samples: a looped sample sustains, a one-shot stops at its end");
        var two = Sine(440, 44100, 4410).Concat(Sine(660, 44100, 4410)).ToArray();
        var le = SampleIns(two, 44100, 69, true);
        le.Sample!.LoopEnd = 4410;
        var leA = Mono(Custom(le, (0, 8, 69)));
        Check(PowerAt(leA, 440, 0.3, 0.9) > 100 * PowerAt(leA, 660, 0.3, 0.9), "samples: loopEnd keeps the part after the loop from sounding");

        // through the synth path: filter, velocity, pan
        var filtered = SampleIns(Sine(440, 44100, 4410), 44100, 69, true);
        filtered.Filter = new FilterSettings { Type = "highpass", CutoffHz = 6000, Resonance = 0 };
        Check(Rms(Mono(Custom(filtered, (0, 8, 69))), 0.2, 0.8) < 0.2 * Rms(sustained, 0.2, 0.8), "samples: the instrument filter applies to a sample");

        // JSON round trip, determinism, precedence
        var song = Custom(SampleIns(Sine(440, 22050, 2205), 22050, 69, true), (0, 4, 69), (4, 4, 76), (8, 4, 57));
        var r1 = Renderer.Render(song, con, 0, -1, 1);
        string json = ProjectIO.ToJson(song);
        var back = ProjectIO.FromJson(json);
        Check(r1.AsSpan().SequenceEqual(Renderer.Render(song, con, 0, -1, 1)) && r1.AsSpan().SequenceEqual(Renderer.Render(back, con, 0, -1, 1)) && ProjectIO.ToJson(back) == json,
            "samples: deterministic, and the project JSON round trip is identical");
        Check(!ProjectIO.ToJson(con.CreateSong()).Contains("\"sample\""), "samples: instruments without a sample write no 'sample' field");
        var both = SampleIns(Sine(440, 44100, 4410), 44100, 69, true);
        both.Wave = "saw"; both.Fm = new FmPatch { Operators = { new FmOperator() } };
        var bothA = Mono(Custom(both, (0, 8, 69)));
        Check(PowerAt(bothA, 440, 0.1, 0.9) > 200 * PowerAt(bothA, 1320, 0.1, 0.9), "samples: the sample takes precedence over wave / fm");
        both.Drum = new DrumPatch();
        var bw = Custom(both, (0, 8, 69));
        Check(SynthFeatures.FindWarnings(bw, con).Any(w => w.Contains("sample is ignored")), "samples: a drum / dx / analog patch overrides the sample, with a warning");

        // authentic sample consoles
        foreach (string id in new[] { "snes", "amiga" })
        {
            var c2 = Consoles.Get(id);
            var s2 = c2.CreateSong("t");
            s2.EchoEnabled = false; s2.Bpm = 120; s2.LengthSteps = 16;
            var ins = SampleIns(Sine(440, 22050, 2205), 22050, 69, true, "sample");
            ins.Id = 900; s2.Instruments.Add(ins);
            s2.Channels[0].Notes.Add(new Note { Step = 0, Length = 8, Pitch = 69, Volume = 15, Instrument = 900 });
            var a = Renderer.Render(s2, c2, 0, -1, 0.5);
            var m = new float[a.Length / 2];
            for (int i = 0; i < m.Length; i++) m[i] = (a[2 * i] + a[2 * i + 1]) * 0.5f;
            Check(a.All(float.IsFinite) && PowerAt(m, 440, 0.1, 0.9) > 50 * PowerAt(m, 600, 0.1, 0.9) && PowerAt(m, 440, 0.1, 0.9) > 1e-6 && SynthFeatures.FindWarnings(s2, c2).Count == 0,
                $"samples: {id} plays a user sample at the right pitch");
        }
        var nes = Consoles.Get("nes");
        var ns = nes.CreateSong("t");
        ns.LengthSteps = 16;
        var kick = Sine(90, 22050, 4000);
        for (int i = 0; i < kick.Length; i++) kick[i] *= (float)Math.Exp(-i / 900.0);
        var di = SampleIns(kick, 22050, 60, false, "dpcm");
        di.Id = 900; ns.Instruments.Add(di);
        int dch = Array.FindIndex(nes.Channels, c => c.Kind == "dpcm");
        ns.Channels[dch].Notes.Add(new Note { Step = 0, Length = 4, Pitch = 60, Volume = 15, Instrument = 900 });
        ns.Channels[0].Notes.Add(new Note { Step = 0, Length = 4, Pitch = 60, Volume = 15, Instrument = 900 });
        var na = Renderer.Render(ns, nes, 0, -1, 0.5);
        var nw = SynthFeatures.FindWarnings(ns, nes);
        Check(na.All(float.IsFinite) && Renderer.Measure(na).Peak > 0.02 && nw.Any(w => w.StartsWith("channel 0:") && w.Contains("cannot play samples")), "samples: NES DPCM plays a user sample; a pulse channel reports it cannot");
        var gb = Consoles.Get("gb");
        var gs = gb.CreateSong("t");
        gs.Instruments[0].Sample = di.Sample;
        Check(SynthFeatures.FindWarnings(gs, gb).Any(w => w.Contains("no sample channel")), "samples: a console without sample channels reports that the sample is ignored");

        // SoundFont reader
        var sfBytes = MakeSf2();
        var sf = SoundFont.Parse(sfBytes);
        Check(sf.Name == "SelfTest Font" && sf.Presets.Count == 2 && sf.Presets[0] is { Name: "Test Tone", Bank: 0, Program: 5 } && sf.Presets[1] is { Name: "Test Kit", Bank: 128, IsDrumKit: true },
            "soundfont: lists the presets with bank and program");
        var sfNotes = new List<string>();
        var tone = sf.Import(sf.Find("0:5")!, "synth", 60, 64, sfNotes)[0];
        Check(tone.Name == "Test Tone" && tone.Sample is { Rate: 22050, RootNote: 69, LoopStart: 0, Frames: 2205 } && Math.Abs(tone.AttackMs - 50) <= 2 && Math.Abs(tone.DecayMs - 500) <= 5 && Math.Abs(tone.Sustain - 0.1) < 0.005
              && sfNotes.Any(n => n.Contains("several key zones")),
            $"soundfont: melodic preset -> one looped instrument with root key and ADSR (attack {tone.AttackMs} ms, decay {tone.DecayMs} ms, sustain {tone.Sustain})");
        var high = sf.Import(sf.Find("test tone")!, "synth", 84)[0];
        Check(high.Sample is { Rate: 44100, RootNote: 81, Frames: 4410 }, "soundfont: the reference key selects the key zone");
        tone.AttackMs = 0; tone.DecayMs = 0; tone.Sustain = 1;
        var ta = Mono(Custom(tone, (0, 8, 69)));
        Check(PowerAt(ta, 440, 0.1, 0.9) > 100 * PowerAt(ta, 880, 0.1, 0.9) && PowerAt(ta, 440, 0.1, 0.9) > 1e-5, "soundfont: the imported instrument plays 440 Hz at A4");
        var kit = sf.Import(sf.Find("Test Kit")!);
        Check(kit.Count == 3 && kit.Select(k => k.DefaultNote).SequenceEqual(new int?[] { 36, 38, 42 }) && kit.All(k => k.Sample is { LoopStart: -1 } s && s.RootNote == k.DefaultNote) && kit[1].Name == "Test Kit Drum1",
            "soundfont: percussion preset -> one one-shot drum per key with defaultNote");
        bool sfRejects = true;
        try { SoundFont.Parse(MakeSf2(sf3Flag: true)); sfRejects = false; } catch (InvalidDataException e) { sfRejects &= e.Message.Contains("sf3"); }
        try { SoundFont.Parse(Encoding.ASCII.GetBytes("RIFF\0\0\0\0WAVEfmt ")); sfRejects = false; } catch (InvalidDataException) { }
        int crashes = 0, parsed = 0;
        for (int cut = 16; cut < sfBytes.Length; cut += 97)
        {
            try { var part = SoundFont.Parse(sfBytes[..cut]); foreach (var p in part.Presets) part.Import(p); parsed++; }
            catch (InvalidDataException) { }
            catch (Exception) { crashes++; }
        }
        var rnd = new Random(7);
        for (int k = 0; k < 300; k++)
        {
            var fuzz = (byte[])sfBytes.Clone();
            for (int j = 0; j < 6; j++) fuzz[rnd.Next(sfBytes.Length - 900, sfBytes.Length)] = (byte)rnd.Next(256); // the pdta area is at the end
            try { var part = SoundFont.Parse(fuzz); foreach (var p in part.Presets) part.Import(p); }
            catch (InvalidDataException) { }
            catch (Exception) { crashes++; }
        }
        Check(sfRejects && crashes == 0, $"soundfont: .sf3, non-SoundFont, truncated and corrupted files give an error message, never a crash ({crashes} crashes)");

        // hostile sample data
        var hs = con.CreateSong("hostile");
        hs.LengthSteps = 16; hs.EchoEnabled = false;
        var hostile = new[]
        {
            new SampleData { Data = "this is not base64 !!!", Rate = 0, RootNote = 999 },
            new SampleData { Data = "", LoopStart = 5 },
            new SampleData { Data = SampleData.Encode(Sine(440, 44100, 500)), Rate = int.MaxValue, RootNote = -50, FineTuneCents = double.NaN, LoopStart = 499, LoopEnd = -7 },
            new SampleData { Data = SampleData.Encode(Sine(440, 44100, 500)), Rate = -3, LoopStart = 10, LoopEnd = 11 },
            new SampleData { Data = SampleData.Encode(Sine(440, 44100, 500)), LoopStart = 100, LoopEnd = 100000, FineTuneCents = 1e9 },
            new SampleData { Data = SampleData.Placeholder("AAAA") },
            new SampleData { Data = "AAA=" },
        };
        for (int i = 0; i < hostile.Length; i++)
        {
            hs.Instruments.Add(new Instrument { Id = 900 + i, Name = "h" + i, Sample = hostile[i], Filter = new FilterSettings() });
            hs.Channels[i % 4].Notes.Add(new Note { Step = i, Length = 3, Pitch = 20 + i * 15, Volume = 15, Instrument = 900 + i });
        }
        var ha = Renderer.Render(hs, con, 0, -1, 1);
        var hw = SynthFeatures.FindWarnings(hs, con);
        Check(ProjectIO.FindProblem(hs) == null && ha.All(float.IsFinite) && Renderer.Measure(ha).Peak <= 1.0 && hw.Count(w => w.Contains("sample")) >= 6,
            $"samples: hostile sample data renders finite and is reported ({hw.Count(w => w.Contains("sample"))} warnings)");
        hs.Instruments[^1].Sample = new SampleData { Data = null! };
        Check(ProjectIO.FindProblem(hs) != null, "samples: FindProblem reports null sample data");
        Check(SampleData.IsPlaceholder(SampleData.Placeholder(imp.Data)) && !SampleData.IsPlaceholder(imp.Data) && SampleData.Placeholder(imp.Data) == "<3800 bytes>", "samples: the display placeholder is recognised");
    }
}
