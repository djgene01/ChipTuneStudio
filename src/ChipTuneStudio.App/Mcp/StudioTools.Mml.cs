using System.IO;
using System.Text.Json.Nodes;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App.Mcp;

// Music Macro Language (MML): import_mml creates/loads a full song from MML text or a .mml file,
// write_mml writes MML onto one channel of the current song, and export_mml reads the current song (or a channel) as MML.
public sealed partial class StudioTools
{
    public const long MaxMmlBytes = 4L * 1024 * 1024;
    public static readonly string[] MmlExtensions = { ".mml", ".txt" };

    public static (Song song, MmlReport report, List<string> repairs) LoadMmlText(string text, MmlImportOptions options)
    {
        var song = Mml.Parse(text, options, out var report);
        var repairs = new List<string>();
        song = SongValidator.Repair(song, repairs);
        return (song, report, repairs);
    }

    public static (Song song, MmlReport report, List<string> repairs) LoadMmlFile(string path, MmlImportOptions options)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("MML file not found: " + path);
        long size = new FileInfo(path).Length;
        if (size > MaxMmlBytes) throw new ArgumentException($"'{Path.GetFileName(path)}' is too large for an MML file (limit {MaxMmlBytes / (1024 * 1024)} MB)");
        options.Name ??= Path.GetFileNameWithoutExtension(path);
        return LoadMmlText(File.ReadAllText(path), options);
    }

    object ImportMml(JsonObject a)
    {
        string? text = Str(a, "mml");
        string? rawPath = Str(a, "path");
        if (string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(rawPath))
            throw new ArgumentException("Provide either 'mml' (MML text) or 'path' (a .mml file on disk)");

        var options = new MmlImportOptions
        {
            ConsoleId = Str(a, "console"),
            Name = Str(a, "name"),
            Bpm = Num(a, "bpm"),
            StepsPerBeat = Int(a, "stepsPerBeat"),
        };

        string? resolvedPath = null;
        Song song; MmlReport report; List<string> repairs;
        if (!string.IsNullOrWhiteSpace(rawPath))
        {
            resolvedPath = StudioPaths.Resolve(rawPath, MmlExtensions);
            (song, report, repairs) = LoadMmlFile(resolvedPath, options);
        }
        else
        {
            (song, report, repairs) = LoadMmlText(text!, options);
        }

        _w.LoadSong(song, null, dirty: true);
        _w.ShowStatus($"MML IMPORTED · {report.NotesImported} NOTES");
        return new
        {
            console = report.Console,
            bpm = report.Bpm,
            stepsPerBeat = report.StepsPerBeat,
            lengthSteps = report.LengthSteps,
            notesImported = report.NotesImported,
            channelsUsed = report.ChannelsUsed,
            file = resolvedPath,
            warnings = report.Warnings,
            repairs,
            song = SongView(),
        };
    }

    object WriteMml(JsonObject a)
    {
        int ch = Int(a, "channel") ?? throw new ArgumentException("'channel' (0-based index) is required");
        string mml = Str(a, "mml") ?? throw new ArgumentException("'mml' text is required");
        int startStep = Int(a, "startStep") ?? 0;
        bool clear = Bool(a, "clear") ?? false;

        int placed = Mml.ParseTrack(mml, Song, Con, ch, startStep, clear, out var report);
        _w.SongEdited($"write MML on {Song.Channels[ch].Name}");
        _w.ShowStatus($"MML · {placed} NOTES ON {Song.Channels[ch].Name.ToUpperInvariant()}");
        return new
        {
            channel = ch,
            channelName = Song.Channels[ch].Name,
            notesPlaced = placed,
            lengthSteps = Song.LengthSteps,
            warnings = report.Warnings,
        };
    }

    object ExportMml(JsonObject a)
    {
        int? ch = Int(a, "channel");
        if (ch is int ci && (ci < 0 || ci >= Song.Channels.Count))
            throw new ArgumentException($"channel {ci} does not exist (song has {Song.Channels.Count} channels)");

        string text = Mml.Export(Song, Con, ch);
        string? outPath = null;
        if (Str(a, "path") is { } rawPath && !string.IsNullOrWhiteSpace(rawPath))
        {
            outPath = StudioPaths.ResolveForWrite(rawPath, MmlExtensions);
            File.WriteAllText(outPath, text);
            _w.ShowStatus($"EXPORTED {Path.GetFileName(outPath)}");
        }
        return new
        {
            console = Con.Id,
            channel = ch,
            exported = outPath,
            mml = text,
        };
    }

    void RegisterMml()
    {
        const string syntax =
            "MML syntax: optional headers #title, #console, #bpm, #stepsPerBeat, #loop, #echo; " +
            "channels as A..Z at line start (A=ch 0, B=ch 1...), 'ch0:' / 'track 0:', or comma-separated tracks; " +
            "notes c..b with +/#/-, duration 1..64 (or dotted ., exact =steps), ties (& or ^), rests r, MIDI note n60, " +
            "polyphonic chords (c e g)4, tempo t150, octave o4 / > / <, default length l8, volume v0..15, gate q1..8, " +
            "instruments @1 or @\"FM Harpsichord\", @vol(0.8), @pan(-0.5), loops [ ... | ... ]n, comments ; or //.";

        Add("import_mml",
            "Create and load a complete multi-track song from Music Macro Language (MML) text or a .mml file on disk, replacing the current song. " +
            "Ideal for composing full chiptunes concisely in one call. " + syntax,
            Schema("\"mml\":{\"type\":\"string\",\"description\":\"MML source text (provide either mml or path)\"}," +
                   "\"path\":{\"type\":\"string\",\"description\":\"Path to a .mml file on disk (absolute, or relative to workspace)\"}," +
                   "\"console\":{\"type\":\"string\",\"description\":\"Console id override (else #console header or nes)\"}," +
                   "\"name\":{\"type\":\"string\",\"description\":\"Song title override (else #title header)\"}," +
                   "\"bpm\":{\"type\":\"number\",\"description\":\"BPM override (else #bpm or t<bpm>)\"}," +
                   "\"stepsPerBeat\":{\"type\":\"integer\",\"description\":\"Grid steps per beat override (default 4)\"}"),
            ImportMml);

        Add("write_mml",
            "Write Music Macro Language (MML) directly onto a single channel of the current song (optionally clearing it first or starting at startStep). " +
            "Great for writing or revising one part (melody, bass, drums) in compact notation. " + syntax,
            Schema("\"channel\":{\"type\":\"integer\",\"description\":\"0-based channel index\"}," +
                   "\"mml\":{\"type\":\"string\",\"description\":\"MML commands for this channel, e.g. '@\\\"FM Synth Bass\\\" o2 l8 v14 [d d > d < d]4'\"}," +
                   "\"startStep\":{\"type\":\"integer\",\"description\":\"Step to start writing at (default 0)\"}," +
                   "\"clear\":{\"type\":\"boolean\",\"description\":\"Clear existing notes on this channel first (default false)\"}", "channel", "mml"),
            WriteMml);

        Add("export_mml",
            "Read the current song (or a single channel) as clean, compact MML text, and optionally save it to a .mml file. " +
            "Use this to inspect an existing song's notes in a token-efficient format before editing.",
            Schema("\"channel\":{\"type\":\"integer\",\"description\":\"Optional 0-based channel index (omit for the whole song)\"}," +
                   "\"path\":{\"type\":\"string\",\"description\":\"Optional .mml output file path (relative to workspace or absolute)\"}"),
            ExportMml);
    }
}
