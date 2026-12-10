using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.Cli;

/// <summary>Headless companion to ChipTune Studio: console catalog, offline rendering, example projects, project info.</summary>
public static partial class Program
{
    const string Usage = """
        chiptune-cli - ChipTune Studio command line

        usage:
          chiptune-cli consoles [outPath]
              Write the console catalog JSON (consoles, channels, default instruments) to stdout or a file.
          chiptune-cli render <project.chiptune.json> <out.wav> [--tail seconds] [--loops n]
              Render a project to a 16-bit 44.1 kHz stereo WAV. --tail adds ring-out time (default 0),
              --loops plays the song n times back to back (default 1). The whole render may be at most 60 minutes.
          chiptune-cli example <consoleId|studio-synth> <out.chiptune.json>
              Write the built-in example track of a console as a project file. "studio-synth" is the showcase of the
              studio console's synth features (DX FM, filters, sidechain, automation, reverb / delay, limiter).
          chiptune-cli info <project.chiptune.json>
              Print a JSON summary of a project, including peak / RMS of its render and the limiter drive
              (peak level going into the output limiter; above 1.2 the tanh soft clipper is squashing the mix),
              plus "analysis": LUFS, crest factor, clipping, limiter / compressor gain reduction, an 8-band spectrum,
              per-channel levels and warnings about ignored or clamped synth features.
          chiptune-cli analyze <project.chiptune.json> [--tail seconds]
              Print only the render analysis JSON (the same object as "analysis" of info).
          chiptune-cli dx7 <file.syx> [--json out.json]
              List the voices of a Yamaha DX7 SysEx file (32-voice bulk dump or single voice). --json writes them as
              studio-console instruments ([{name, for, dx:{...}}]) ready to paste into a project's "instruments".
          chiptune-cli dx7 --export <project.chiptune.json> <out.syx>
              Write the DX instruments of a project (instrument.dx, at most 32) as a DX7 32-voice bulk dump.
          chiptune-cli sf2 <file.sf2> [--json out.json] [--presets "name or bank:program, ..."] [--key 60]
              List the presets of a SoundFont 2 file (bank:program, name, zones). --json writes presets as instruments with
              embedded samples ([{name, for, sample:{...}}]): all of them, or only those named by --presets. A melodic
              preset gives one instrument (the key zone around --key), a percussion preset (bank 128) one drum per key.
          chiptune-cli midi <in.mid> <out.chiptune.json> [--console id] [--steps-per-beat n] [--kit default|808|909]
              Import a Standard MIDI File as a project for a console (default: studio) and print what went where:
              MIDI channel 10 becomes the drums, the other parts go to the console's channels (busiest first) with
              instruments chosen from the General MIDI programs. --kit picks the studio drum kit.
          chiptune-cli midi --export <project.chiptune.json> <out.mid>
              Write a project's notes as a Standard MIDI File (format 1; no sounds, effects or automation).
          chiptune-cli mml <in.mml> <out.chiptune.json> [--console id] [--bpm n] [--steps-per-beat n]
              Import a Music Macro Language (.mml) file as a project.
          chiptune-cli mml --export <project.chiptune.json> <out.mml> [--channel n]
              Export a project (or one channel) as readable Music Macro Language (.mml).
          chiptune-cli gamemusic <in.nsf|.spc|.vgm|.vgz> <out.chiptune.json> [--console id] [--track n] [--seconds s]
                                 [--bpm n] [--loops keep|cut] [--steps-per-beat n] [--kit default|808|909]
              Open game music as a project: NSF (NES, also VRC6), SPC (SNES) and VGM / VGZ (Genesis, Master System,
              arcade YM2151, NES) files are played by emulating their sound program / chips, every channel is followed
              to find its notes, the tempo (and NSF speed) is detected and the first pass of a looping song is kept.
              Default console: the one of the file's chip. --track picks a song of a multi-song NSF.
          chiptune-cli probe [name-filter] [--console id] [--out folder]
              Play one note of each instrument of a console (default: studio; or those whose name contains the filter) on its own and print peak,
              loudness, ring time and brightness; --out also writes each one as a WAV file.
          chiptune-cli selftest
              Run the built-in engine checks (DX7 SysEx round trip, limiter ceiling, effect stability, determinism,
              drum machines, oscillator sync).
        """;

    sealed class CliException(string message) : Exception(message);

    public static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            if (args.Length == 0 || args[0] is "-h" or "--help" or "help" or "/?")
            {
                Console.WriteLine(Usage);
                return args.Length == 0 ? 2 : 0;
            }
            switch (args[0].ToLowerInvariant())
            {
                case "consoles": return CmdConsoles(args);
                case "render": return CmdRender(args);
                case "example": return CmdExample(args);
                case "info": return CmdInfo(args);
                case "analyze": return CmdAnalyze(args);
                case "dx7": return CmdDx7(args);
                case "sf2": return CmdSf2(args);
                case "midi": return CmdMidi(args);
                case "mml": return CmdMml(args);
                case "gamemusic": return CmdGameMusic(args);
                case "probe": { var (pp, po) = Split(args, "--out", "--console"); return Probe.Run(pp, po); }
                case "selftest": return args.Length == 3 && args[1] == "--fixtures" ? SelfTest.WriteFixtures(args[2]) : SelfTest.Run();
                default: throw new CliException($"Unknown command '{args[0]}'. Run 'chiptune-cli --help' for usage.");
            }
        }
        catch (CliException e)
        {
            Console.Error.WriteLine("error: " + e.Message);
            return 2;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException or FormatException)
        {
            Console.Error.WriteLine("error: " + e.Message);
            return 1;
        }
        catch (Exception e) when (Environment.GetEnvironmentVariable("CHIPTUNE_CLI_DEBUG") is not "1")
        {
            // backstop (e.g. AggregateException from the parallel renderer, OutOfMemoryException): one line, not a crash dump
            var inner = e is AggregateException agg ? agg.Flatten().InnerExceptions.FirstOrDefault() ?? e : e;
            Console.Error.WriteLine($"error: {inner.GetType().Name}: {inner.Message} (set CHIPTUNE_CLI_DEBUG=1 for a stack trace)");
            return 1;
        }
    }

    static int CmdConsoles(string[] args)
    {
        if (args.Length > 2) throw new CliException("usage: chiptune-cli consoles [outPath]");
        string json = Consoles.CatalogJson();
        if (args.Length == 2) WriteText(args[1], json);
        else Console.Out.WriteLine(json);
        return 0;
    }

    static int CmdRender(string[] args)
    {
        var (pos, opts) = Split(args, "--tail", "--loops");
        if (pos.Count != 2) throw new CliException("usage: chiptune-cli render <project.chiptune.json> <out.wav> [--tail seconds] [--loops n]");
        double tail = 0;
        int loops = 1;
        if (opts.TryGetValue("--tail", out var t) && (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out tail) || tail < 0 || tail > 600))
            throw new CliException($"--tail expects seconds between 0 and 600, got '{t}'");
        if (opts.TryGetValue("--loops", out var l) && (!int.TryParse(l, out loops) || loops < 1 || loops > 1000))
            throw new CliException($"--loops expects a whole number between 1 and 1000, got '{l}'");

        var (song, con) = LoadProject(pos[0]);
        double estimate = song.DurationSeconds * loops + tail;
        if (estimate > MaxRenderSeconds)
            throw new CliException(string.Create(CultureInfo.InvariantCulture,
                $"The render would be {estimate / 60:0} minutes long; the limit is {MaxRenderSeconds / 60} minutes (reduce --loops or --tail)"));
        var sw = Stopwatch.StartNew();
        var audio = Renderer.RenderLoops(song, con, loops, tail, out double drive);
        sw.Stop();
        EnsureDir(pos[1]);
        WavWriter.Write(pos[1], audio, Renderer.SampleRate);
        var (peak, rms) = Renderer.Measure(audio);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Rendered '{song.Name}' ({con.Id}) -> {Path.GetFullPath(pos[1])}: {audio.Length / 2.0 / Renderer.SampleRate:0.00} s, peak {peak:0.000}, rms {rms:0.000}, limiter drive {drive:0.000}, {sw.ElapsedMilliseconds} ms"));
        if (!UsesLookahead(song)) WarnIfOverdriven(drive);
        return 0;
    }

    static int CmdExample(string[] args)
    {
        if (args.Length != 3) throw new CliException("usage: chiptune-cli example <consoleId|studio-synth> <out.chiptune.json>");
        var song = ExampleSongs.Create(args[1])
            ?? throw new CliException($"Unknown console '{args[1]}'. Valid ids: {string.Join(", ", ExampleSongs.Ids)}");
        WriteText(args[2], ProjectIO.ToJson(song));
        Console.WriteLine($"Wrote example '{song.Name}' ({song.ConsoleId}) -> {Path.GetFullPath(args[2])}");
        return 0;
    }

    static int CmdInfo(string[] args)
    {
        if (args.Length != 2) throw new CliException("usage: chiptune-cli info <project.chiptune.json>");
        var (song, con) = LoadProject(args[1]);
        var sw = Stopwatch.StartNew();
        var audio = Renderer.RenderAnalyzed(song, con, 0, -1, 0, out RenderAnalysis analysis);
        sw.Stop();
        double drive = analysis.LimiterDrive;
        var (peak, rms) = Renderer.Measure(audio);
        bool finite = audio.All(float.IsFinite);
        var info = new
        {
            name = song.Name,
            consoleId = con.Id,
            consoleName = con.Name,
            bpm = song.Bpm,
            stepsPerBeat = song.StepsPerBeat,
            lengthSteps = song.LengthSteps,
            durationSeconds = Math.Round(song.DurationSeconds, 3),
            loop = song.Loop,
            echoEnabled = song.EchoEnabled,
            hasScript = !string.IsNullOrEmpty(song.Script),
            noteCount = song.Channels.Sum(c => c.Notes.Count),
            instrumentCount = song.Instruments.Count,
            channels = song.Channels.Select((c, i) => new
            {
                index = i,
                name = c.Name,
                instrument = c.Instrument,
                instrumentName = song.FindInstrument(c.Instrument)?.Name,
                volume = c.Volume,
                pan = c.Pan,
                muted = c.Muted,
                polyphony = i < con.ChannelCount(song) ? con.SpecOf(song, i).Polyphony : 1,
                notes = c.Notes.Count,
                maxSimultaneousNotes = MaxOverlap(c),
            }),
            render = new
            {
                sampleRate = Renderer.SampleRate,
                peak = Math.Round(peak, 4),
                rms = Math.Round(rms, 4),
                peakDb = peak > 0 ? Math.Round(20 * Math.Log10(peak), 2) : (double?)null,
                rmsDb = rms > 0 ? Math.Round(20 * Math.Log10(rms), 2) : (double?)null,
                limiterDrive = Math.Round(drive, 4),
                limiterOverdriven = analysis.LimiterOverdriven,
                allSamplesFinite = finite,
                renderMs = sw.ElapsedMilliseconds,
            },
            synthFeatures = con.SupportsSynthFeatures,
            analysis,
        };
        Console.WriteLine(JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        if (analysis.LimiterOverdriven) WarnIfOverdriven(drive);
        return finite ? 0 : 1;
    }

    static int CmdAnalyze(string[] args)
    {
        var (pos, opts) = Split(args, "--tail");
        if (pos.Count != 1) throw new CliException("usage: chiptune-cli analyze <project.chiptune.json> [--tail seconds]");
        double tail = 0;
        if (opts.TryGetValue("--tail", out var t) && (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out tail) || tail < 0 || tail > 600))
            throw new CliException($"--tail expects seconds between 0 and 600, got '{t}'");
        var (song, con) = LoadProject(pos[0]);
        var analysis = Renderer.Analyze(song, con, tail);
        Console.WriteLine(analysis.ToJson());
        return analysis.AllSamplesFinite ? 0 : 1;
    }

    static int CmdSf2(string[] args)
    {
        var (pos, opts) = Split(args, "--json", "--presets", "--key");
        if (pos.Count != 1) throw new CliException("usage: chiptune-cli sf2 <file.sf2> [--json out.json] [--presets \"name or bank:program, ...\"] [--key 60]");
        if (!File.Exists(pos[0])) throw new CliException($"SoundFont file not found: {pos[0]}");
        int key = 60;
        if (opts.TryGetValue("--key", out var k) && (!int.TryParse(k, out key) || key < 0 || key > 127)) throw new CliException($"--key expects a MIDI note 0..127, got '{k}'");
        var sf = SoundFont.Load(pos[0]);
        Console.WriteLine($"SoundFont '{sf.Name}': {sf.Presets.Count} presets");
        foreach (var p in sf.Presets)
            Console.WriteLine($"{p.Bank,3}:{p.Program,-3}  {p.Name,-20}  {p.Zones} zone(s){(p.IsDrumKit ? "  [percussion]" : "")}");
        if (opts.TryGetValue("--json", out var outPath))
        {
            var chosen = new List<SfPreset>();
            if (opts.TryGetValue("--presets", out var spec))
                foreach (string s in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    chosen.Add(sf.Find(s) ?? throw new CliException($"No preset '{s}' in this SoundFont (use its name or bank:program)"));
            else chosen.AddRange(sf.Presets);
            var instruments = new List<Instrument>();
            var notes = new List<string>();
            foreach (var p in chosen)
            {
                try { instruments.AddRange(sf.Import(p, "synth", key, 64, notes)); }
                catch (InvalidDataException e) { Console.Error.WriteLine($"warning: {p.Name}: {e.Message}"); }
            }
            foreach (var n in notes) Console.Error.WriteLine("note: " + n);
            WriteText(outPath, JsonSerializer.Serialize(instruments, ProjectIO.Options));
            Console.WriteLine($"Wrote {instruments.Count} instruments -> {Path.GetFullPath(outPath)}");
        }
        return 0;
    }

    static int CmdDx7(string[] args)
    {
        if (args.Length > 1 && args[1] == "--export") return CmdDx7Export(args);
        var (pos, opts) = Split(args, "--json");
        if (pos.Count != 1) throw new CliException("usage: chiptune-cli dx7 <file.syx> [--json out.json]  |  chiptune-cli dx7 --export <project.chiptune.json> <out.syx>");
        if (!File.Exists(pos[0])) throw new CliException($"SysEx file not found: {pos[0]}");
        var voices = DxSysex.Parse(File.ReadAllBytes(pos[0]), out var warnings);
        foreach (var w in warnings) Console.Error.WriteLine("warning: " + w);
        if (voices.Count == 0) throw new CliException($"'{pos[0]}' contains no DX7 voices");
        for (int i = 0; i < voices.Count; i++)
        {
            var (name, patch) = voices[i];
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{i + 1,2}  {name,-10}  algorithm {patch.Algorithm,2}  feedback {patch.Feedback}"));
        }
        if (opts.TryGetValue("--json", out var outPath))
        {
            var instruments = voices.Select(v => DxSysex.ToInstrument(v.name, v.patch)).ToList();
            WriteText(outPath, JsonSerializer.Serialize(instruments, ProjectIO.Options));
            Console.WriteLine($"Wrote {instruments.Count} instruments -> {Path.GetFullPath(outPath)}");
        }
        return 0;
    }

    static int CmdDx7Export(string[] args)
    {
        if (args.Length != 4) throw new CliException("usage: chiptune-cli dx7 --export <project.chiptune.json> <out.syx>");
        var (song, _) = LoadProject(args[2], warn: false);
        var voices = song.Instruments.Where(i => i.Dx != null).Select(i => (i.Name.StartsWith("DX ", StringComparison.Ordinal) ? i.Name[3..] : i.Name, i.Dx!)).ToList();
        if (voices.Count == 0) throw new CliException($"'{args[2]}' has no DX instruments (instrument.dx)");
        if (voices.Count > 32) Console.Error.WriteLine($"warning: the project has {voices.Count} DX instruments; only the first 32 fit into a bulk dump");
        EnsureDir(args[3]);
        File.WriteAllBytes(args[3], DxSysex.EncodeBulk(voices));
        Console.WriteLine($"Wrote {Math.Min(32, voices.Count)} DX7 voices -> {Path.GetFullPath(args[3])}");
        return 0;
    }

    static bool UsesLookahead(Song song) => song.Fx?.Limiter is { Enabled: true };

    // ------------------------------------------------------------------ helpers

    const int MaxRenderSeconds = 3600;
    const double OverdriveThreshold = Renderer.LimiterOverdrive;

    static void WarnIfOverdriven(double drive)
    {
        if (drive > OverdriveThreshold)
            Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"warning: the mix is driving the output limiter (pre-limiter peak {drive:0.00}, full scale = 1.00): lower chord note volumes or track volumes"));
    }

    static int MaxOverlap(Channel c)
    {
        var ev = new List<(int step, int delta)>();
        foreach (var n in c.Notes) { ev.Add((n.Step, 1)); ev.Add((n.End, -1)); }
        ev.Sort((a, b) => a.step != b.step ? a.step.CompareTo(b.step) : a.delta.CompareTo(b.delta));
        int cur = 0, max = 0;
        foreach (var (_, d) in ev) { cur += d; max = Math.Max(max, cur); }
        return max;
    }

    static (Song song, ConsoleTemplate con) LoadProject(string path, bool warn = true)
    {
        if (!File.Exists(path)) throw new CliException($"Project file not found: {path}");
        Song song;
        try { song = ProjectIO.Load(path); }
        catch (JsonException e) { throw new CliException($"'{path}' is not a valid ChipTune project: {e.Message}"); }
        if (ProjectIO.FindProblem(song) is { } problem)
            throw new CliException($"'{path}' is not a valid ChipTune project: {problem}");
        var con = Consoles.Find(song.ConsoleId)
            ?? throw new CliException($"Project uses unknown console '{song.ConsoleId}'. Valid ids: {string.Join(", ", Consoles.All.Select(c => c.Id))}");
        if (warn)
            foreach (var w in SynthFeatures.FindWarnings(song, con)) Console.Error.WriteLine("warning: " + w);
        return (song, con);
    }

    static (List<string> positional, Dictionary<string, string> options) Split(string[] args, params string[] known)
    {
        var pos = new List<string>();
        var opts = new Dictionary<string, string>();
        for (int i = 1; i < args.Length; i++)
        {
            string a = args[i];
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                string key = a, val;
                int eq = a.IndexOf('=');
                if (eq > 0) { key = a[..eq]; val = a[(eq + 1)..]; }
                else if (i + 1 < args.Length) val = args[++i];
                else throw new CliException($"Option {a} needs a value");
                if (!known.Contains(key)) throw new CliException($"Unknown option {key}");
                opts[key] = val;
            }
            else pos.Add(a);
        }
        return (pos, opts);
    }

    static void EnsureDir(string path)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }

    static void WriteText(string path, string text)
    {
        EnsureDir(path);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }
}
