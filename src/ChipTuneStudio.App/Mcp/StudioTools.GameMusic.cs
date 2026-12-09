using System.IO;
using System.Text.Json.Nodes;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;
using ChipTuneStudio.Core.GameMusic;

namespace ChipTuneStudio.App.Mcp;

// Game music files: import_game_music plays an NSF / SPC / VGM / VGZ file in the emulators, follows the chip's channels
// and opens the notes, tempo and loop it found as a new song.
public sealed partial class StudioTools
{
    public const long MaxGameMusicBytes = 64L * 1024 * 1024;

    /// <summary>Read and convert a game music file (shared by the import_game_music tool and the OPEN dialog).</summary>
    public static (Song song, GameMusicReport report, List<string> repairs) LoadGameMusic(string path, GameMusicOptions options)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("File not found: " + path);
        long size = new FileInfo(path).Length;
        if (size > MaxGameMusicBytes) throw new ArgumentException($"'{Path.GetFileName(path)}' is {size / (1024 * 1024)} MB - too large for a game music file");
        var song = GameMusicImport.Import(path, options, out var report);
        var repairs = new List<string>();
        song = SongValidator.Repair(song, repairs);
        return (song, report, repairs);
    }

    static JsonObject GameReportJson(GameMusicReport r)
    {
        var channels = new JsonArray();
        foreach (var c in r.Channels)
        {
            var o = new JsonObject { ["chipChannel"] = c.Name, [c.Drums ? "drumHits" : "notes"] = c.Notes };
            if (c.LowestNote != null) { o["lowest"] = c.LowestNote; o["highest"] = c.HighestNote; }
            channels.Add(o);
        }
        var o2 = new JsonObject
        {
            ["format"] = r.Format, ["chips"] = r.Chips, ["title"] = r.Title, ["game"] = r.Game, ["artist"] = r.Artist,
            ["track"] = r.Track, ["tracksInFile"] = r.Tracks, ["console"] = r.Console, ["secondsPlayed"] = Math.Round(r.SecondsPlayed, 2),
            ["bpm"] = r.Bpm, ["rowMs"] = Math.Round(r.RowSeconds * 1000, 2), ["rowsPerBeat"] = r.RowsPerBeat, ["tempoFit"] = r.TempoFit,
            ["notesFound"] = r.NotesFound, ["chipChannels"] = channels,
        };
        if (r.FramesPerRow is double f) o2["speedFramesPerRow"] = f;
        if (r.LoopBars is double lb) { o2["loopBars"] = lb; o2["loopStartsAtBar"] = (r.LoopStartBars ?? 0) + 1; }
        if (r.Placement != null) o2["placement"] = ReportJson(r.Placement);
        o2["warnings"] = new JsonArray(r.Warnings.Select(w => (JsonNode?)w).ToArray());
        return o2;
    }

    object ImportGameMusic(JsonObject a)
    {
        string path = StudioPaths.Resolve(Str(a, "path") ?? "", GameMusicImport.Extensions);
        var options = new GameMusicOptions { Kit = Str(a, "kit") ?? "default", Name = Str(a, "name") };
        if (Str(a, "console") is { } consoleId && consoleId.Trim().Length > 0)
        {
            if (Consoles.Find(consoleId.Trim()) == null) throw new ArgumentException($"Unknown console '{consoleId}'. Consoles: {string.Join(", ", Consoles.All.Select(c => c.Id))}");
            options.ConsoleId = consoleId.Trim();
        }
        if (Int(a, "track") is { } track) { if (track < 1 || track > 256) throw new ArgumentException("track must be 1..256"); options.Track = track; }
        if (Num(a, "seconds") is { } secs) { if (secs < 1 || secs > GameMusicImport.MaxSeconds) throw new ArgumentException($"seconds must be 1..{GameMusicImport.MaxSeconds}"); options.Seconds = secs; }
        if (Num(a, "bpm") is { } bpm) { if (bpm < 20 || bpm > 999) throw new ArgumentException("bpm must be 20..999"); options.Bpm = bpm; }
        if (Bool(a, "keepLoops") == true) options.CutLoop = false;
        if (Int(a, "stepsPerBeat") is { } spb)
        {
            if (spb < 1 || spb > SongValidator.MaxStepsPerBeat) throw new ArgumentException($"stepsPerBeat must be 1..{SongValidator.MaxStepsPerBeat}");
            options.StepsPerBeat = spb;
        }
        var (song, report, repairs) = LoadGameMusic(path, options);
        if ((report.Placement?.NotesImported ?? 0) == 0) throw new ArgumentException("Nothing was imported: " + string.Join("; ", report.Warnings.Concat(report.Placement?.Warnings ?? new())));
        _w.LoadSong(song, null, dirty: true);
        _w.ShowStatus($"{report.Format} IMPORTED · {report.Placement!.NotesImported} NOTES · {report.Bpm:0.#} BPM");
        var result = GameReportJson(report);
        result["file"] = path;
        if (repairs.Count > 0) result["repairs"] = new JsonArray(repairs.Select(w => (JsonNode?)w).ToArray());
        result["song"] = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(SongView(), Compact));
        return result;
    }

    void RegisterGameMusic()
    {
        Add("import_game_music",
            "Open a game music file the user has on disk as a NEW song (replacing the current one - save first if it matters), to see its notes, speed and tempo or to make a cover / remix. " +
            "Formats: NSF (NES; also the Konami VRC6 expansion; multi-song files - pick one with 'track'), SPC (SNES), VGM / VGZ (Mega Drive / Genesis YM2612 + PSG, Master System / Game Gear SN76489, arcade / X68000 YM2151, NES APU). " +
            "How: the file's own sound program (NSF 6502 code, SPC700 code) or register log (VGM) is played in an emulator; every chip channel is followed frame by frame to find where notes start and end " +
            "(key-ons, pitch moves of more than half a semitone - vibrato stays one note - and volume re-attacks); the beat grid is then found from the note starts (reported as bpm, 'rowMs' = the finest rhythm step, and for NSF the tracker 'speed' in frames per row), " +
            "and the first pass of a looping song is kept ('loopBars'; keepLoops:true keeps everything played). Pitch of SNES samples is measured from the sample itself; samples without a clear pitch, the NES noise / DPCM channels, PSG noise and Genesis DAC samples become drums (kick / snare / hat ... guessed; swap by ear). " +
            "'console' defaults to the console of the file's chip (nes, vrc6, snes, genesis, sms, x68000) with each chip channel on the channel of the same name; \"studio\" gives every chip channel its own polyphonic synth track for a remix. " +
            "Limits: arpeggio effects become fast runs of short notes, slides become chromatic steps, a song that changes tempo mid-way gets one tempo (see 'tempoFit' and 'warnings'; pass 'bpm' to force one); FDS / VRC7 / MMC5 / Namco 163 / Sunsoft 5B expansion channels and VGM chips other than the ones above are not converted. " +
            "'seconds' = how long to play (default: VGM the whole log, SPC its tag length, NSF 150 s; at most 600). A relative path is looked up in the workspace folder (Documents\\ChipTune Studio). " +
            "Example: {\"path\":\"C:\\\\Music\\\\game.nsf\",\"track\":3} or {\"path\":\"stage1.vgz\",\"console\":\"studio\"}.",
            Schema("\"path\":{\"type\":\"string\",\"description\":\"Path of the .nsf / .spc / .vgm / .vgz file (absolute, or relative to the workspace folder)\"}," +
                   "\"console\":{\"type\":\"string\",\"description\":\"Console id (default: the file's own chip; \\\"studio\\\" for a remix)\"}," +
                   "\"track\":{\"type\":\"integer\",\"description\":\"Song number inside an NSF, 1-based (default: the file's start song)\"}," +
                   "\"seconds\":{\"type\":\"number\",\"description\":\"How long to play the file, 1..600 (default automatic)\"}," +
                   "\"bpm\":{\"type\":\"number\",\"description\":\"Use this tempo instead of the detected one\"}," +
                   "\"keepLoops\":{\"type\":\"boolean\",\"description\":\"true = keep every pass of a looping song (default: only the first)\"}," +
                   "\"stepsPerBeat\":{\"type\":\"integer\",\"description\":\"Grid of the new song, 1..48 (default: chosen from the music)\"}," +
                   "\"kit\":{\"type\":\"string\",\"enum\":[\"default\",\"808\",\"909\"],\"description\":\"Drum kit on the studio console\"}," +
                   "\"name\":{\"type\":\"string\",\"description\":\"Song name (default: the title in the file)\"}", "path"),
            ImportGameMusic);
    }
}
