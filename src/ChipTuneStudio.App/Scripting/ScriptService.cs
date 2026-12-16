using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using ChipTuneStudio.App.Audio;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App.Scripting;

/// <summary>Path rules shared by the MCP tools, the script runner and the UI: relative paths live in the workspace folder.</summary>
public static class StudioPaths
{
    public static string Workspace => PythonHost.DefaultWorkspaceDir;

    /// <summary>
    /// Resolve a user/script supplied path: relative paths go under the workspace; the extension must be one of the allowed ones.
    /// Touches nothing on disk (it is also used to look files up) - writers call <see cref="ResolveForWrite"/>.
    /// </summary>
    public static string Resolve(string? path, params string[] extensions)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A file path is required");
        path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        if (!Path.IsPathFullyQualified(path))
        {
            if (Path.IsPathRooted(path)) throw new ArgumentException($"'{path}' is neither a full path (C:\\...) nor a plain relative path");
            path = Path.Combine(Workspace, path);
        }
        string full = Path.GetFullPath(path);
        if (!extensions.Any(e => full.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"The path must end in {string.Join(" or ", extensions)} (got '{Path.GetFileName(full)}')");
        return full;
    }

    /// <summary><see cref="Resolve"/> for a file that is about to be written: the parent folder is created.</summary>
    public static string ResolveForWrite(string? path, params string[] extensions)
    {
        string full = Resolve(path, extensions);
        if (Path.GetDirectoryName(full) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
        return full;
    }
}

public sealed record ExportInfo(string Path, string Format, double Seconds, long Bytes)
{
    /// <summary>Short mix summary of the exported audio (MixAdvisor.Summary): peak dB, LUFS, clipping, limiter state, warnings.</summary>
    public JsonObject? Analysis { get; init; }
    /// <summary>Set for a MIDI export: what was written (tracks, notes).</summary>
    public MidiExportReport? Midi { get; init; }

    /// <summary>The export as it appears in tool results.</summary>
    public JsonObject ToJson()
    {
        var o = new JsonObject { ["path"] = Path, ["format"] = Format, ["seconds"] = Seconds, ["bytes"] = Bytes };
        if (Midi != null) { o["tracks"] = Midi.Tracks; o["notes"] = Midi.Notes; o["drumNotes"] = Midi.DrumNotes; }
        else o["analysis"] = Analysis?.DeepClone();
        return o;
    }
}

/// <summary>Offline render + encode. Thread-agnostic: give it a Song nobody else is mutating (a clone).</summary>
public static class AudioExport
{
    public static readonly string[] Extensions = { ".wav", ".mp3", ".mid", ".midi" };

    public static string FormatOf(string path, string? requested)
    {
        string? f = requested?.Trim().TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(f))
            f = path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ? "mp3"
                : path.EndsWith(".mid", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".midi", StringComparison.OrdinalIgnoreCase) ? "mid" : "wav";
        if (f == "midi") f = "mid";
        if (f is not ("wav" or "mp3" or "mid")) throw new ArgumentException($"Unknown export format '{requested}': use \"wav\", \"mp3\" or \"mid\" (a Standard MIDI File of the notes)");
        return f;
    }

    /// <summary>Resolve the output path for an export: appends/validates the extension for the chosen format.</summary>
    public static (string path, string format) Target(string? path, string? requestedFormat)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A file path is required");
        string format = FormatOf(path, requestedFormat);
        string full = StudioPaths.Resolve(path, Extensions);
        if (!full.EndsWith("." + format, StringComparison.OrdinalIgnoreCase) && !(format == "mid" && full.EndsWith(".midi", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Format \"{format}\" does not match the file extension of '{Path.GetFileName(full)}'");
        return (StudioPaths.ResolveForWrite(path, Extensions), format);
    }

    /// <summary>The limits of one export. They match what the Python package's export() accepts, so nothing is clamped behind a script's back.</summary>
    public const int MaxLoops = 100;
    public const double MaxTailSeconds = 60, MaxSeconds = 3600;

    /// <summary>Length of the audio an export would produce (after the lower bounds are applied).</summary>
    public static double EstimateSeconds(Song song, int loops, double tailSeconds) =>
        song.DurationSeconds * Math.Max(1, loops) + (double.IsFinite(tailSeconds) ? Math.Max(0, tailSeconds) : 1.5);

    /// <summary>
    /// Render and write one file. Values above the limits are refused (never silently shortened); everything that can be
    /// checked is checked before the render, which can take a long time. <paramref name="ct"/> is honoured before the render
    /// and before the file is written (a render in progress runs to its end).
    /// </summary>
    public static ExportInfo Export(Song song, ConsoleTemplate con, string fullPath, string format, int bitrateKbps = 192, int loops = 1, double tailSeconds = 1.5,
        CancellationToken ct = default)
    {
        if (format == "mid")
        {
            // a MIDI file holds the notes, not audio: nothing is rendered (loops / tail / bitrate do not apply)
            ct.ThrowIfCancellationRequested();
            var bytes = Midi.Export(song, con, out var midi);
            try { File.WriteAllBytes(fullPath, bytes); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { throw new IOException($"Cannot write '{fullPath}': {ex.Message}"); }
            return new ExportInfo(fullPath, "mid", Math.Round(song.DurationSeconds, 2), bytes.Length) { Midi = midi };
        }
        if (loops > MaxLoops) throw new ArgumentException($"loops must be 1..{MaxLoops} (got {loops})");
        if (double.IsFinite(tailSeconds) && tailSeconds > MaxTailSeconds)
            throw new ArgumentException(FormattableString.Invariant($"tailSeconds must be 0..{MaxTailSeconds} (got {tailSeconds})"));
        loops = Math.Max(1, loops);
        tailSeconds = double.IsFinite(tailSeconds) ? Math.Max(0, tailSeconds) : 1.5;
        return ExportAudio(song, con, fullPath, format, 0, -1, bitrateKbps, loops, tailSeconds, ct);
    }

    /// <summary>Export one pass of the prepared playback range [fromStep, toStep), without a release tail.</summary>
    public static ExportInfo ExportLoop(Song song, ConsoleTemplate con, string path, string format, int fromStep, int toStep)
    {
        // Render accepts sentinel values and clamps ranges; never export a different selection silently.
        if (fromStep < 0 || fromStep >= song.LengthSteps)
            throw new ArgumentOutOfRangeException(nameof(fromStep), fromStep, "The loop must start within the song.");
        if (toStep <= fromStep || toStep > song.LengthSteps)
            throw new ArgumentOutOfRangeException(nameof(toStep), toStep, "The loop must end after its start and no later than the end of the song.");
        ArgumentException.ThrowIfNullOrWhiteSpace(format);
        (path, format) = Target(path, format);
        if (format is not ("wav" or "mp3"))
            throw new ArgumentException("Loop export supports WAV and MP3 only.", nameof(format));
        return ExportAudio(song, con, path, format, fromStep, toStep, bitrateKbps: 192, loops: 1, tailSeconds: 0, ct: default);
    }

    static ExportInfo ExportAudio(Song song, ConsoleTemplate con, string fullPath, string format, int fromStep, int toStep,
        int bitrateKbps, int loops, double tailSeconds, CancellationToken ct)
    {
        double estimate = toStep < 0 ? EstimateSeconds(song, loops, tailSeconds) : (toStep - fromStep) * song.StepSeconds;
        if (estimate > MaxSeconds) throw new ArgumentException($"The export would be {estimate / 60:0} minutes long; the limit is 60 minutes (reduce loops)");
        if (format == "mp3" && !Mp3Encoder.IsAvailable(out string? reason))
            throw new InvalidOperationException("MP3 export is not available on this PC: " + reason + " Export a WAV instead.");

        // The renderer keeps one buffer per channel plus the stereo mix in memory for the whole length.
        long need = (con.ChannelCount(song) + 2L) * (long)(estimate * Renderer.SampleRate) * sizeof(float);
        long have = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        if (have > 0 && need > have * 0.8)
            throw new InvalidOperationException(FormattableString.Invariant(
                $"Rendering {estimate / 60:0} minutes on {con.Name} needs about {need / 1e9:0.0} GB of memory, but this PC has {have / 1e9:0.0} GB. Export a shorter song or fewer loops."));

        // Fail fast on a path that cannot be written, before minutes of rendering (an existing file is not truncated by this).
        bool existed = File.Exists(fullPath);
        try { using (new FileStream(fullPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read)) { } }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new IOException($"Cannot write '{fullPath}': {ex.Message}");
        }
        if (!existed) { try { File.Delete(fullPath); } catch { } }

        ct.ThrowIfCancellationRequested();
        // one pass of a song of ordinary length is measured while it renders (the audio is the same as Render's)
        float[] audio;
        JsonObject analysis;
        if (loops <= 1 && estimate <= MixAdvisor.MaxAnalyzeSeconds)
        {
            audio = Renderer.RenderAnalyzed(song, con, fromStep, toStep, tailSeconds, out RenderAnalysis measured);
            analysis = MixAdvisor.Summary(measured);
        }
        else
        {
            audio = loops > 1
                ? Renderer.RenderLoops(song, con, loops, tailSeconds, out double drive)
                : Renderer.Render(song, con, fromStep, toStep, tailSeconds, out drive);
            analysis = MixAdvisor.SummaryOfAudio(audio, song, con, drive);
        }
        ct.ThrowIfCancellationRequested();
        if (format == "mp3")
            Mp3Encoder.Encode(audio, Renderer.SampleRate, fullPath, Math.Clamp(bitrateKbps <= 0 ? 192 : bitrateKbps, 32, 320));
        else WavWriter.Write(fullPath, audio, Renderer.SampleRate);
        return new ExportInfo(fullPath, format, Math.Round(audio.Length / 2.0 / Renderer.SampleRate, 2), new FileInfo(fullPath).Length) { Analysis = analysis };
    }
}

/// <summary>Turns untrusted project JSON (from a script or a file) into a Song the studio can safely load.</summary>
public static partial class SongValidator
{
    public const int MaxSteps = 32768, MaxNotesPerChannel = 100_000, MaxBpm = 999, MaxStepsPerBeat = 48;
    /// <summary>Longest song the studio renders (one pass), in seconds.</summary>
    public const double MaxSeconds = 3600;

    /// <summary>
    /// A song handed over by a script. Throws InvalidDataException when it breaks the project contract (unknown console,
    /// wrong channel count, instrument ids that do not exist, ...) - such a song is rejected as a whole, never guessed at.
    /// Out-of-range values (bpm, volumes, mono overlaps, ...) are repaired and reported as warnings.
    /// </summary>
    public static Song FromJson(JsonNode? node, List<string> warnings)
    {
        if (node is not JsonObject) throw new InvalidDataException("the song must be a JSON object (project format)");
        Song song;
        try { song = node.Deserialize<Song>(ProjectIO.Options) ?? throw new InvalidDataException("empty song"); }
        catch (JsonException ex) { throw new InvalidDataException("the song is not valid project JSON: " + ex.Message); }
        return Repair(song, warnings, strict: true);
    }

    /// <summary>
    /// Makes a song safe to load and reports what was changed. With <paramref name="strict"/> (script results) structural
    /// mistakes throw instead of being patched up; without it (project files, possibly old or hand-edited) they are repaired.
    /// Every synth field (filter / unison / dx, fx, sends, duck, eq, automation, note velocity / pan) is kept and clamped.
    /// <paramref name="hints"/> receives the engine's notes about features it will ignore (SynthFeatures.FindWarnings);
    /// when null they are appended to <paramref name="warnings"/>.
    /// </summary>
    public static Song Repair(Song song, List<string> warnings, bool strict = false, List<string>? hints = null)
    {
        var con = Consoles.Find(song.ConsoleId ?? "")
            ?? throw new InvalidDataException($"unknown consoleId '{song.ConsoleId}'. Known ids: {string.Join(", ", Consoles.All.Select(c => c.Id))}");
        if (strict) RequireStructure(song, con);
        song.ConsoleId = con.Id;
        void Warn(string w) { if (warnings.Count < 40 && !warnings.Contains(w)) warnings.Add(w); }

        if (string.IsNullOrWhiteSpace(song.Name)) song.Name = "Untitled";
        if (song.Name.Length > 120) song.Name = song.Name[..120];
        double bpm = double.IsFinite(song.Bpm) ? Math.Clamp(song.Bpm, 20, MaxBpm) : con.DefaultBpm;
        if (bpm != song.Bpm) { Warn($"bpm {song.Bpm} was clamped to {bpm} (allowed 20..{MaxBpm})"); song.Bpm = bpm; }
        int spb = Math.Clamp(song.StepsPerBeat, 1, MaxStepsPerBeat);
        if (spb != song.StepsPerBeat) { Warn($"stepsPerBeat {song.StepsPerBeat} was clamped to {spb} (allowed 1..{MaxStepsPerBeat})"); song.StepsPerBeat = spb; }
        int len = Math.Clamp(song.LengthSteps, 1, MaxSteps);
        if (len != song.LengthSteps) { Warn($"lengthSteps {song.LengthSteps} was clamped to {len} (allowed 1..{MaxSteps})"); song.LengthSteps = len; }
        if (song.DurationSeconds > MaxSeconds)
            throw new InvalidDataException(FormattableString.Invariant($"the song would be {song.DurationSeconds / 60:0} minutes long ({song.LengthSteps} steps at {song.Bpm:0.#} bpm, {song.StepsPerBeat} steps per beat); the limit is 60 minutes"));
        if (song.Script is { Length: > 2_000_000 }) song.Script = null;

        // instruments
        song.Instruments ??= new();
        song.Instruments.RemoveAll(i => i == null);
        if (song.Instruments.Count == 0)
        {
            song.Instruments = con.CreateSong().Instruments;
            Warn("the song had no instruments; the console's default instrument set was added");
        }
        var seen = new HashSet<int>();
        int nextId = song.Instruments.Max(i => i.Id) + 1;
        foreach (var ins in song.Instruments)
        {
            if (ins.Id <= 0 || !seen.Add(ins.Id))
            {
                Warn($"instrument '{ins.Name}' had a missing or duplicate id {ins.Id}; it was renumbered to {nextId}");
                ins.Id = nextId++;
                seen.Add(ins.Id);
            }
            if (RepairInstrument(ins))
                Warn($"instrument {ins.Id} ('{ins.Name}'): out-of-range filter / unison / subLevel / glideMs / dx / analog / drum / fm operator wave values were clamped");
        }

        // song effects and song-level automation
        if (song.Fx is { } fx)
        {
            if (fx.Reverb == null && fx.Delay == null && fx.Chorus == null && fx.Compressor == null && fx.Limiter == null) song.Fx = null;
            else if (RepairFx(fx)) Warn("song.fx: out-of-range effect values were clamped");
        }
        var songLanes = song.Automation;
        if (RepairLanes(ref songLanes, false)) Warn("song.automation: out-of-range points were clamped");
        song.Automation = songLanes;

        // channels: count and order must match the console
        song.Channels ??= new();
        song.Channels.RemoveAll(c => c == null);
        if (song.Channels.Count > con.MaxChannels)
        {
            int extraNotes = song.Channels.Skip(con.MaxChannels).Sum(c => c.Notes?.Count ?? 0);
            Warn($"the song has {song.Channels.Count} channels but {con.Name} allows {con.MaxChannels}; the extra channels ({extraNotes} notes) were dropped");
            song.Channels.RemoveRange(con.MaxChannels, song.Channels.Count - con.MaxChannels);
        }
        else if (song.Channels.Count < con.Channels.Length)
        {
            Warn($"the song has {song.Channels.Count} channels but {con.Name} has {con.Channels.Length}; empty channels were added");
            while (song.Channels.Count < con.Channels.Length) song.Channels.Add(new Channel { Instrument = 0 });
        }

        for (int c = 0; c < song.Channels.Count; c++)
        {
            var ch = song.Channels[c];
            if (ch.Polyphony is int cp)
            {
                if (!con.FlexibleChannels) { ch.Polyphony = null; Warn($"channel {c}: 'polyphony' only applies on the studio console and was removed"); }
                else if (cp < 1 || cp > ConsoleTemplate.MaxPolyphony) { ch.Polyphony = Math.Clamp(cp, 1, ConsoleTemplate.MaxPolyphony); Warn($"channel {c}: polyphony {cp} was clamped to 1..{ConsoleTemplate.MaxPolyphony}"); }
            }
            if (ch.Role != null && (c < con.Channels.Length || string.IsNullOrWhiteSpace(ch.Role))) ch.Role = null;
            var spec = con.SpecOf(song, c);
            if (string.IsNullOrWhiteSpace(ch.Name)) ch.Name = spec.Name;
            // 0..1 is the normal fader range; the engine accepts a boost above 1
            ch.Volume = double.IsFinite(ch.Volume) ? Math.Clamp(ch.Volume, 0, MaxChannelVolume) : 1;
            ch.Pan = double.IsFinite(ch.Pan) ? Math.Clamp(ch.Pan, -1, 1) : 0;
            if (RepairChannelExtras(ch)) Warn($"channel '{ch.Name}': out-of-range send / duck / eq / automation values were clamped");
            if (song.FindInstrument(ch.Instrument) == null)
            {
                var fallback = song.FindInstrument(spec.DefaultInstrument) ?? song.Instruments[0];
                if (ch.Instrument != 0) Warn($"channel '{ch.Name}' referenced unknown instrument id {ch.Instrument}; using {fallback}");
                ch.Instrument = fallback.Id;
            }

            ch.Notes ??= new();
            int before = ch.Notes.Count;
            ch.Notes.RemoveAll(n => n == null || n.Step < 0 || n.Step >= MaxSteps);
            if (ch.Notes.Count > MaxNotesPerChannel) ch.Notes.RemoveRange(MaxNotesPerChannel, ch.Notes.Count - MaxNotesPerChannel);
            if (ch.Notes.Count != before) Warn($"channel '{ch.Name}': {before - ch.Notes.Count} notes outside steps 0..{MaxSteps - 1} were dropped");
            bool clamped = false, badInst = false, outOfRange = false;
            foreach (var n in ch.Notes)
            {
                int p = Math.Clamp(n.Pitch, 0, 127), v = Math.Clamp(n.Volume, 0, 15), l = Math.Clamp(n.Length, 1, MaxSteps);
                if (p != n.Pitch || v != n.Volume || l != n.Length) clamped = true;
                n.Pitch = p; n.Volume = v; n.Length = l;
                if (RepairNoteExtras(n)) clamped = true;
                if (n.Instrument is { } id && song.FindInstrument(id) == null) { n.Instrument = null; badInst = true; }
                if (p < spec.MinNote || p > spec.MaxNote) outOfRange = true;
            }
            if (clamped) Warn($"channel '{ch.Name}': some note pitches (0..127), volumes (0..15), lengths, velocities (0..127) or pans (-1..1) were clamped");
            if (badInst) Warn($"channel '{ch.Name}': notes referencing unknown instrument ids now use the channel instrument");
            if (outOfRange) Warn($"channel '{ch.Name}': some notes are outside its playable range {Music.NoteName(spec.MinNote)}..{Music.NoteName(spec.MaxNote)}; the chip will clamp them");

            ch.Notes.Sort((a, b) => a.Step != b.Step ? a.Step.CompareTo(b.Step) : a.Pitch.CompareTo(b.Pitch));
            int most = MaxSimultaneous(ch.Notes);
            if (spec.Polyphony <= 1)
            {
                if (most > 1)
                {
                    var notes = ch.Notes.ToList();
                    ch.Notes.Clear();
                    foreach (var n in notes) ch.Place(n, 1);
                    Warn($"channel '{ch.Name}' is monophonic: overlapping notes were trimmed ({notes.Count - ch.Notes.Count} removed). Use an arpeggio instrument or more channels for chords, or the 'studio' console");
                }
            }
            else if (most > spec.Polyphony)
                Warn($"channel '{ch.Name}' plays up to {most} notes at once but its polyphony is {spec.Polyphony}; surplus notes that start together are dropped (highest first), otherwise the voice that ended earliest is reused");
        }

        int last = song.Channels.Max(c => c.Notes.Count > 0 ? c.Notes.Max(n => n.Step) : -1);
        if (last >= song.LengthSteps) Warn($"some notes start after the end of the song (lengthSteps {song.LengthSteps}, last note at step {last}); they will not be played");

        // the engine's own structural check is the last word: nothing that cannot be rendered reaches the studio
        if (ProjectIO.FindProblem(song) is { } problem) throw new InvalidDataException(problem);
        // things the engine will ignore (synth features on a classic console, sends without an effect, unknown automation params ...)
        var engineNotes = SynthFeatures.FindWarnings(song, con);
        for (int i = 0; i < engineNotes.Count; i++)
        {
            if (i == 20) { (hints ?? warnings).Add($"... and {engineNotes.Count - 20} more notes of this kind"); break; }
            if (hints != null) hints.Add(engineNotes[i]); else Warn(engineNotes[i]);
        }
        return song;
    }

    /// <summary>The structural rules of the project format that a script must get right (see the session protocol).</summary>
    static void RequireStructure(Song song, ConsoleTemplate con)
    {
        var instruments = song.Instruments;
        if (instruments == null || instruments.Count == 0 || instruments.Any(i => i == null))
            throw new InvalidDataException($"the song has no (or null) instruments; start from the default instruments of '{con.Id}' (catalog.json, or chiptune.Song(\"{con.Id}\"))");
        var ids = new HashSet<int>();
        foreach (var ins in instruments)
            if (ins.Id <= 0 || !ids.Add(ins.Id))
                throw new InvalidDataException($"instrument '{ins.Name}' has a missing or duplicate id ({ins.Id}); instrument ids must be unique and >= 1");
        string Known() => ids.Count <= 12 ? string.Join(", ", ids.Order()) : $"{ids.Min()}..{ids.Max()} ({ids.Count} instruments)";

        var channels = song.Channels;
        int count = channels?.Count ?? 0;
        if (count < con.Channels.Length || count > con.MaxChannels)
            throw new InvalidDataException($"the song has {count} channels but {con.Name} ('{con.Id}') has {con.Channels.Length}: " +
                                           $"{string.Join(", ", con.Channels.Select(c => c.Name))}. Channel count and order must match the console" +
                                           (con.FlexibleChannels ? $" (the studio console may have extra tracks after these, up to {con.MaxChannels} in all)" : ""));
        for (int c = 0; c < count; c++)
        {
            var ch = channels![c] ?? throw new InvalidDataException($"channel {c} is null");
            if (!ids.Contains(ch.Instrument))
                throw new InvalidDataException($"channel {c} ('{channels![c]!.Name}') uses instrument id {ch.Instrument}, which is not one of the song's instruments (ids {Known()})");
            if (ch.Notes == null) continue;
            foreach (var n in ch.Notes)
                if (n?.Instrument is { } id && !ids.Contains(id))
                    throw new InvalidDataException($"a note on channel {c} ('{channels![c]!.Name}') at step {n.Step} uses instrument id {id}, which is not one of the song's instruments (ids {Known()})");
        }
    }

    /// <summary>The largest number of notes sounding at the same step.</summary>
    public static int MaxSimultaneous(IReadOnlyList<Note> notes)
    {
        if (notes.Count < 2) return notes.Count;
        var events = new List<(int step, int delta)>(notes.Count * 2);
        foreach (var n in notes) { events.Add((n.Step, 1)); events.Add((n.Step + Math.Max(1, n.Length), -1)); }
        events.Sort((a, b) => a.step != b.step ? a.step.CompareTo(b.step) : a.delta.CompareTo(b.delta));
        int cur = 0, max = 0;
        foreach (var (_, d) in events) { cur += d; if (cur > max) max = cur; }
        return max;
    }
}

public sealed class ScriptRunOptions
{
    public string? Code { get; init; }
    public string? Path { get; init; }
    public int TimeoutSeconds { get; init; } = 60;
    public bool Load { get; init; } = true;
    public IReadOnlyList<string>? Args { get; init; }
    /// <summary>Who started it, shown in the SCRIPT view: "CLAUDE (MCP)" or "STUDIO".</summary>
    public string Origin { get; init; } = "STUDIO";
    /// <summary>Render the loaded song once more to report a short mix summary (run_python does; the RUN button does not).
    /// A script can always ask for the full analysis with "analyze": true in result.json.</summary>
    public bool Analyze { get; init; }
}

public sealed class ScriptRunOutcome
{
    public bool Ok { get; set; }
    public int ExitCode { get; set; } = -1;
    public bool TimedOut { get; set; }
    public bool Cancelled { get; set; }
    public double Seconds { get; set; }
    /// <summary>Time the studio spent after the script exited: validating/loading the song, saves and audio exports.</summary>
    public double ApplySeconds { get; set; }
    public string Stdout { get; set; } = "";
    public string Stderr { get; set; } = "";
    /// <summary>Set when the script could not be run or its results could not be applied (host-side problem).</summary>
    public string? Error { get; set; }
    public List<string> Warnings { get; } = new();
    public bool SongLoaded { get; set; }
    public string? LoadedSongName { get; set; }
    public bool Playing { get; set; }
    public List<ExportInfo> Exported { get; } = new();
    public List<string> Saved { get; } = new();
    public string? SessionDir { get; set; }
    public string Code { get; set; } = "";
    /// <summary>Mix analysis of the song the script loaded: the short summary, or the full RenderAnalysis + hints when the script asked with "analyze": true (null when not measured).</summary>
    public JsonObject? Analysis { get; set; }
}

/// <summary>
/// Runs Python song scripts with the bundled interpreter and applies their result.json to the studio.
/// The Python process, rendering and encoding run off the UI thread; only song loading touches the UI thread.
/// </summary>
public sealed class ScriptService
{
    public const int MaxTimeoutSeconds = 600;
    /// <summary>The most audio one script run may ask the studio to render in total (all its exports together), in seconds.</summary>
    public const double MaxExportSecondsPerRun = 7200;

    readonly MainWindow _w;
    readonly object _hostGate = new();
    PythonHost? _hostOk;
    string? _hostProblem;
    DateTime _hostFailedAtUtc;
    readonly Lazy<string> _catalog = new(() => Consoles.CatalogJson());
    readonly object _gate = new();
    CancellationTokenSource? _cts;
    bool _running;

    public ScriptService(MainWindow window) { _w = window; }

    /// <summary>
    /// Only a working interpreter is remembered for the life of the process (and re-checked: its folder can disappear).
    /// A failure - a probe that timed out during a virus scan, say - is retried, at most every 30 seconds.
    /// </summary>
    (PythonHost? host, string? problem) LocateHost()
    {
        lock (_hostGate)
        {
            if (_hostOk != null && File.Exists(_hostOk.PythonExe)) return (_hostOk, null);
            _hostOk = null;
            if (_hostProblem != null && DateTime.UtcNow - _hostFailedAtUtc < TimeSpan.FromSeconds(30)) return (null, _hostProblem);
            try
            {
                _hostOk = PythonHost.Locate(AppContext.BaseDirectory, out string? problem);
                _hostProblem = _hostOk == null ? problem ?? "Python runtime not found" : null;
            }
            catch (Exception ex) { _hostProblem = ex.Message; }
            if (_hostOk == null) _hostFailedAtUtc = DateTime.UtcNow;
            return (_hostOk, _hostProblem);
        }
    }

    /// <summary>The interpreter (located on first use; may take a few seconds the first time - do not call on the UI thread).</summary>
    public PythonHost? Host => LocateHost().host;
    public string? HostProblem => LocateHost().problem;
    public bool IsRunning { get { lock (_gate) return _running; } }

    public string? ApiDocPath => Host is { } h ? Path.Combine(h.LibraryDir, "chiptune", "API.md") : null;
    public bool HasPackage => Host is { } h && File.Exists(Path.Combine(h.LibraryDir, "chiptune", "__init__.py"));

    /// <summary>Kill the running script (if any); once it has exited, skip the saves / exports that have not started yet.</summary>
    public void Cancel()
    {
        lock (_gate) { try { _cts?.Cancel(); } catch (ObjectDisposedException) { } }
    }

    T Ui<T>(Func<T> f) => _w.Dispatcher.Invoke(f);
    void Ui(Action a) => _w.Dispatcher.Invoke(a);

    public async Task<ScriptRunOutcome> RunAsync(ScriptRunOptions o)
    {
        var outcome = new ScriptRunOutcome();
        CancellationTokenSource cts;
        lock (_gate)
        {
            if (_running)
            {
                outcome.Error = "Another script is still running (or its exports are still being rendered) in the studio. Wait for it to finish (or press CANCEL in the SCRIPT view) and try again.";
                return outcome;
            }
            _running = true;
            _cts = cts = new CancellationTokenSource();
        }

        bool announced = false;
        try
        {
            // ---- off the UI thread from here on
            await Task.Yield();
            await Task.Run(async () =>
            {
                string code;
                if (o.Code != null) code = o.Code;
                else
                {
                    string path = StudioPaths.Resolve(o.Path, ".py");
                    if (!File.Exists(path)) throw new FileNotFoundException("Script file not found: " + path);
                    code = File.ReadAllText(path);
                }
                if (string.IsNullOrWhiteSpace(code)) throw new ArgumentException("The script is empty");
                outcome.Code = code;

                string inputJson = Ui(() => { _w.ScriptRunStarted(code, o.Origin); return ProjectIO.ToJson(_w.Song); });
                announced = true;

                var host = Host ?? throw new InvalidOperationException("Python is not available: " + HostProblem);
                Directory.CreateDirectory(StudioPaths.Workspace);
                int timeout = Math.Clamp(o.TimeoutSeconds <= 0 ? 60 : o.TimeoutSeconds, 1, MaxTimeoutSeconds);
                ScriptResult res;
                try
                {
                    res = await host.RunAsync(new ScriptRequest(code, null, inputJson, _catalog.Value, StudioPaths.Workspace, timeout, o.Args), cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    outcome.Cancelled = true;
                    outcome.Error = "The script was stopped by the user.";
                    return;
                }
                outcome.ExitCode = res.ExitCode;
                outcome.TimedOut = res.TimedOut;
                outcome.Seconds = Math.Round(res.Seconds, 2);
                outcome.Stdout = res.Stdout;
                outcome.Stderr = res.Stderr;
                outcome.SessionDir = res.SessionDir;

                var applyClock = System.Diagnostics.Stopwatch.StartNew();
                try { Apply(res, o, code, inputJson, outcome, cts.Token); }
                finally { outcome.ApplySeconds = Math.Round(applyClock.Elapsed.TotalSeconds, 2); }
                outcome.Ok = res.Succeeded && outcome.Error == null;
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            outcome.Error = ex.Message;
        }
        finally
        {
            lock (_gate) { _running = false; _cts = null; }
            cts.Dispose();
            try
            {
                if (announced) Ui(() => _w.ScriptRunFinished(outcome));
                else Ui(() => _w.ScriptRunFailedToStart(outcome));
            }
            catch { /* window closing */ }
        }
        return outcome;
    }

    /// <summary>
    /// Apply result.json: load the song, write saves, render exports, start playback. Runs on a worker thread.
    /// <paramref name="ct"/> (the CANCEL button / window closing) stops it between files; the script's timeoutSeconds does not
    /// apply here, the exports are bounded by <see cref="MaxExportSecondsPerRun"/> instead.
    /// </summary>
    void Apply(ScriptResult res, ScriptRunOptions o, string code, string inputJson, ScriptRunOutcome outcome, CancellationToken ct)
    {
        if (res.ResultJson == null)
        {
            if (res.Succeeded)
                outcome.Warnings.Add("The script finished without telling the studio anything (no result.json): nothing was loaded or exported. " +
                                     "End the script with song.load() and/or song.export(...) from the chiptune package - see get_python_api.");
            return;
        }
        JsonObject root;
        try { root = JsonNode.Parse(res.ResultJson) as JsonObject ?? throw new InvalidDataException("result.json is not a JSON object"); }
        catch (Exception ex)
        {
            outcome.Error = "The script's result.json could not be read: " + ex.Message;
            return;
        }

        if (root["warnings"] is JsonArray ws)
            foreach (var w in ws)
                if (w is JsonValue wv && wv.TryGetValue(out string? s) && !string.IsNullOrWhiteSpace(s) && outcome.Warnings.Count < 60) outcome.Warnings.Add(s);

        bool hasSong = root["song"] is JsonObject;
        if (root["song"] is not (null or JsonObject))
            outcome.Error = "The song was not loaded: result.json \"song\" must be a project object (or null).";
        bool hasWork = hasSong || root["exports"] is JsonArray { Count: > 0 } || root["saves"] is JsonArray { Count: > 0 };
        if (!res.Succeeded && hasWork)
            outcome.Warnings.Add("The script failed after it had already asked the studio to load/save/export; those requests were still carried out with the state at that point.");

        // ---- the song to load
        Song? loaded = null;
        if (hasSong)
        {
            try
            {
                loaded = SongValidator.FromJson(root["song"], outcome.Warnings);
                loaded.Script = code;
            }
            catch (Exception ex) { outcome.Error = "The song was not loaded: " + ex.Message; }
        }
        bool songRejected = hasSong && loaded == null;
        if (loaded != null && o.Load)
        {
            var toLoad = loaded;
            // dirty: the song exists in no file yet (a save request below marks it saved again)
            Ui(() => _w.LoadSong(ProjectIO.Clone(toLoad), null, dirty: true));
            outcome.SongLoaded = true;
            outcome.LoadedSongName = loaded.Name;
        }

        // "song": null in saves/exports means the loaded song - or the song open in the studio when the script loaded none
        Song? fallback = loaded;
        Song Default()
        {
            if (songRejected) throw new InvalidDataException("it refers to the script's song, which was rejected");
            if (fallback == null)
            {
                fallback = SongValidator.Repair(ProjectIO.FromJson(inputJson), new List<string>());
            }
            return fallback;
        }
        Song SongOf(JsonNode? entry)
        {
            if (entry?["song"] is JsonObject so)
            {
                var s = SongValidator.FromJson(so, outcome.Warnings);
                s.Script ??= code;
                return s;
            }
            return Default();
        }

        // ---- project saves
        int failed = 0, done = 0;
        int requested = Math.Min(50, (root["saves"] as JsonArray)?.Count ?? 0) + Math.Min(50, (root["exports"] as JsonArray)?.Count ?? 0);
        bool stopped = false;
        if (requested > 0) Ui(() => _w.ScriptExporting(requested));
        if (root["saves"] is JsonArray saves)
            foreach (var entry in saves.Take(50))
            {
                if (ct.IsCancellationRequested) { stopped = true; break; }
                string? raw = Text(entry?["path"]);
                try
                {
                    string path = StudioPaths.ResolveForWrite(raw, ".chiptune.json");
                    // the loaded song: "song": null, or the very same snapshot that was loaded (song.load(); song.save_project(...))
                    bool isLoaded = entry?["song"] is not JsonObject || JsonNode.DeepEquals(entry["song"], root["song"]);
                    ProjectIO.Save(SongOf(entry), path);
                    outcome.Saved.Add(path);
                    if (isLoaded && outcome.SongLoaded) Ui(() => _w.MarkSaved(path));
                    done++;
                }
                catch (Exception ex) { failed++; outcome.Warnings.Add($"Save '{raw}' failed: {ex.Message}"); }
            }

        // ---- audio exports (rendered here, after the script has exited)
        double budget = MaxExportSecondsPerRun;
        if (!stopped && root["exports"] is JsonArray exports)
            foreach (var entry in exports.Take(50))
            {
                if (ct.IsCancellationRequested) { stopped = true; break; }
                string? raw = Text(entry?["path"]);
                try
                {
                    var (path, format) = AudioExport.Target(raw, Text(entry?["format"]));
                    var song = SongOf(entry);
                    int bitrate = (int)Math.Round(Number(entry?["bitrateKbps"]) ?? 192);
                    int loops = (int)Math.Clamp(Math.Round(Number(entry?["loops"]) ?? 1), int.MinValue, int.MaxValue);
                    double tail = Number(entry?["tailSeconds"]) ?? 1.5;
                    double seconds = format == "mid" ? 0 : AudioExport.EstimateSeconds(song, loops, tail);
                    if (seconds <= AudioExport.MaxSeconds && seconds > budget)
                        throw new InvalidOperationException(FormattableString.Invariant(
                            $"skipped: one script run can export at most {MaxExportSecondsPerRun / 60:0} minutes of audio in total, and the exports before this one left {budget / 60:0.#} minutes"));
                    outcome.Exported.Add(AudioExport.Export(song, Consoles.Get(song.ConsoleId), path, format, bitrate, loops, tail, ct));
                    budget -= seconds;
                    done++;
                }
                catch (OperationCanceledException) { stopped = true; break; }
                catch (Exception ex) { failed++; outcome.Warnings.Add($"Export '{raw}' failed: {ex.Message}"); }
            }
        if (stopped)
        {
            int skipped = requested - done - failed;
            outcome.Cancelled = true;
            outcome.Warnings.Add($"Stopped by the user after the script had finished: {skipped} requested save/export{(skipped == 1 ? " was" : "s were")} not carried out.");
            outcome.Error ??= $"Stopped by the user: {skipped} requested save/export{(skipped == 1 ? " was" : "s were")} not carried out.";
        }
        if (failed > 0)
            outcome.Error ??= $"{failed} requested save/export{(failed == 1 ? "" : "s")} failed - see warnings.";

        // ---- mix analysis: "analyze": true in result.json asks for the full report; run_python always gets the short summary
        bool wantFull = root["analyze"] is JsonValue av && av.TryGetValue(out bool ab) && ab;
        if (!stopped && !songRejected && (wantFull || (o.Analyze && outcome.SongLoaded)))
        {
            try
            {
                var song = ProjectIO.Clone(Default());
                if (song.DurationSeconds + 1.5 > MixAdvisor.MaxAnalyzeSeconds)
                    outcome.Warnings.Add($"The mix analysis was skipped: the song is longer than {MixAdvisor.MaxAnalyzeSeconds / 60:0} minutes.");
                else
                {
                    var measured = MixAdvisor.Analyze(song, Consoles.Get(song.ConsoleId));
                    // "analyze": true -> the whole RenderAnalysis (the shape API.md documents) plus hints; otherwise the short summary
                    outcome.Analysis = wantFull ? MixAdvisor.Full(measured) : MixAdvisor.Summary(measured);
                    string line = MixAdvisor.StatusLine(measured);
                    Ui(() => _w.ShowStatus("MIX: " + line, measured.LimiterOverdriven || measured.ClippedSamples > 0));
                }
            }
            catch (Exception ex) { outcome.Warnings.Add("The mix analysis failed: " + ex.Message); }
        }

        // ---- playback
        if (!stopped && root["play"] is JsonValue pv && pv.TryGetValue(out bool play) && play)
        {
            if (outcome.SongLoaded || !hasSong)
            {
                Ui(() => _w.StartPlayback(0));
                outcome.Playing = true;
            }
            else outcome.Warnings.Add("play was requested but the song was not loaded into the studio, so nothing is playing");
        }
    }

    static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    static double? Number(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue(out double d) && double.IsFinite(d)) return d;
        if (v.TryGetValue(out string? s) && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double p)) return p;
        return null;
    }
}
