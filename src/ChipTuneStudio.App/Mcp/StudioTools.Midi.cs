using System.IO;
using System.Text.Json.Nodes;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App.Mcp;

// Standard MIDI Files: import_midi turns a .mid file into a new song for a console, export_midi writes the notes of
// the current song as a .mid file.
public sealed partial class StudioTools
{
    public const long MaxMidiBytes = 16L * 1024 * 1024;
    public static readonly string[] MidiExtensions = { ".mid", ".midi" };

    /// <summary>Read and convert a MIDI file (shared by the import_midi tool and the OPEN dialog).</summary>
    public static (Song song, MidiImportReport report, List<string> repairs) LoadMidi(string path, MidiImportOptions options)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("MIDI file not found: " + path);
        long size = new FileInfo(path).Length;
        if (size > MaxMidiBytes) throw new ArgumentException($"'{Path.GetFileName(path)}' is {size / (1024 * 1024)} MB - too large for a MIDI file (limit {MaxMidiBytes / (1024 * 1024)} MB)");
        options.Name ??= Path.GetFileNameWithoutExtension(path);
        var song = Midi.Import(MidiFile.Load(path), options, out var report);
        var repairs = new List<string>();
        song = SongValidator.Repair(song, repairs);
        return (song, report, repairs);
    }

    static JsonObject ReportJson(MidiImportReport r)
    {
        var parts = new JsonArray();
        foreach (var p in r.Parts)
        {
            var o = new JsonObject { ["track"] = p.Track, ["trackName"] = p.TrackName, ["midiChannel"] = p.MidiChannel };
            if (p.Program is int pr) { o["program"] = pr; o["family"] = Midi.Families[Math.Clamp(pr, 0, 127) / 8]; } else o["drums"] = true;
            o["notes"] = p.Notes;
            o["channel"] = p.Channel; o["instrument"] = p.Instrument; o["imported"] = p.Imported;
            if (p.Dropped > 0) o["dropped"] = p.Dropped;
            if (p.Shifted > 0) o["octaveShifted"] = p.Shifted;
            if (p.MergedTracks > 1) o["mergedTracks"] = p.MergedTracks;
            if (p.Note != null) o["note"] = p.Note;
            parts.Add(o);
        }
        return new JsonObject
        {
            ["console"] = r.Console, ["midiFormat"] = r.Format, ["ticksPerQuarter"] = r.Ppq, ["bpm"] = r.Bpm, ["stepsPerBeat"] = r.StepsPerBeat, ["lengthSteps"] = r.LengthSteps,
            ["notesInFile"] = r.NotesInFile, ["notesImported"] = r.NotesImported, ["notesDropped"] = r.NotesDropped, ["notesOctaveShifted"] = r.NotesShifted,
            ["tracksAdded"] = r.TracksAdded, ["parts"] = parts, ["warnings"] = new JsonArray(r.Warnings.Select(w => (JsonNode?)w).ToArray()),
        };
    }

    static List<int>? IntList(JsonObject a, string key, int lo, int hi)
    {
        if (a[key] is null) return null;
        if (a[key] is not JsonArray arr) throw new ArgumentException($"'{key}' must be an array of whole numbers {lo}..{hi}");
        var list = new List<int>();
        foreach (var n in arr)
        {
            if (n is not JsonValue v || !v.TryGetValue(out double d) || d != Math.Floor(d) || d < lo || d > hi) throw new ArgumentException($"'{key}' must be an array of whole numbers {lo}..{hi}");
            list.Add((int)d);
        }
        return list.Count == 0 ? null : list;
    }

    object ImportMidi(JsonObject a)
    {
        string path = StudioPaths.Resolve(Str(a, "path") ?? "", MidiExtensions);
        string consoleId = (Str(a, "console") ?? Consoles.StudioId).Trim();
        if (Consoles.Find(consoleId) == null) throw new ArgumentException($"Unknown console '{consoleId}'. Consoles: {string.Join(", ", Consoles.All.Select(c => c.Id))}");
        var options = new MidiImportOptions
        {
            ConsoleId = consoleId, Kit = Str(a, "kit") ?? "default", Name = Str(a, "name"),
            Tracks = IntList(a, "tracks", 1, 10000), Channels = IntList(a, "channels", 1, 16),
        };
        if (Int(a, "stepsPerBeat") is { } spb)
        {
            if (spb < 1 || spb > SongValidator.MaxStepsPerBeat) throw new ArgumentException($"stepsPerBeat must be 1..{SongValidator.MaxStepsPerBeat}");
            options.StepsPerBeat = spb;
        }
        var (song, report, repairs) = LoadMidi(path, options);
        if (report.NotesImported == 0) throw new ArgumentException("Nothing was imported: " + (report.Warnings.Count > 0 ? string.Join("; ", report.Warnings) : "the file has no notes"));
        _w.LoadSong(song, null, dirty: true);
        _w.ShowStatus($"MIDI IMPORTED · {report.NotesImported} NOTES");
        var result = ReportJson(report);
        result["file"] = path;
        if (repairs.Count > 0) result["repairs"] = new JsonArray(repairs.Select(w => (JsonNode?)w).ToArray());
        result["song"] = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(SongView(), Compact));
        return result;
    }

    object ExportMidi(JsonObject a)
    {
        string path = StudioPaths.ResolveForWrite(Str(a, "path") ?? "", MidiExtensions);
        var bytes = Midi.Export(Song, Con, out var rep);
        if (rep.Notes == 0) throw new ArgumentException("The song has no notes to export");
        File.WriteAllBytes(path, bytes);
        _w.ShowStatus($"EXPORTED {Path.GetFileName(path)}");
        return new
        {
            exported = path, format = "mid", bytes = rep.Bytes, tracks = rep.Tracks, notes = rep.Notes, drumNotes = rep.DrumNotes, trackSummary = rep.TrackSummary,
            note = "A MIDI file holds the notes only: instrument sounds, effects and automation are not in it (General MIDI programs are guessed from the instrument names).",
        };
    }

    void RegisterMidi()
    {
        Add("import_midi",
            "Open a Standard MIDI File (.mid, format 0 or 1) the user has on disk as a NEW song, replacing the current one (save first if it matters). 'console' chooses the sound chip (default \"studio\", the polyphonic one, which fits most files; " +
            "any id of list_consoles works). What happens: the first tempo sets the bpm (later tempo changes are not followed - reported in 'warnings'); note times are quantised to steps, with stepsPerBeat chosen automatically " +
            "(4, or 6 / 8 / 12 / 16 / 24 when the file has triplets or finer notes) unless given; MIDI channel 10 becomes the console's drums (General MIDI drum keys -> kick, snare, hats, toms, crash, ride ...; " +
            "on the studio console 'kit' picks \"default\", \"808\" or \"909\"); all tracks of channel 10 together are ONE drum part (files that put every drum on its own track are fine), and on the studio console every General MIDI percussion key 27..87 has a sound (the 'GM ...' instruments cover congas, bongos, timbales, agogo, tambourine, triangle, guiro, cuica and the extra cymbals; keys outside that range are played an octave away and reported); every other (track, channel) part goes to one console channel, busiest part first, with an instrument chosen from its General MIDI program " +
            "(piano -> a piano / keys sound, bass -> a bass, strings -> strings / pad, and so on - change them afterwards with set_channel). " +
            "The studio console adds tracks for parts beyond its 12 channels (up to 32 in all, named after the MIDI tracks) and raises a track's polyphony (up to 32) where the music needs it, so a full General MIDI arrangement normally imports without dropped notes ('tracksAdded' and a warning say what was raised). The classic consoles have a fixed number of channels: parts that do not fit are left out and listed. On monophonic chips a part that plays chords keeps only its top line ('dropped' counts the rest); " +
            "notes outside a channel's range are moved by octaves ('octaveShifted'). Use 'tracks' (1-based track numbers) or 'channels' (MIDI channels 1..16) to import only some parts - e.g. to choose which parts get a small chip's channels. " +
            "Not imported: controllers (volume, pan, pitch bend), program changes in mid-song, lyrics. Returns the report (per part: where it went, instrument, imported / dropped counts) and the new song's overview. " +
            "A relative path is looked up in the workspace folder (Documents\\ChipTune Studio). Example: {\"path\":\"C:\\\\Music\\\\theme.mid\",\"console\":\"nes\",\"channels\":[1,2,3,10]}.",
            Schema("\"path\":{\"type\":\"string\",\"description\":\"Path of the .mid / .midi file (absolute, or relative to the workspace folder)\"}," +
                   "\"console\":{\"type\":\"string\",\"description\":\"Console id from list_consoles (default studio)\"}," +
                   "\"stepsPerBeat\":{\"type\":\"integer\",\"description\":\"Grid of the new song, 1..48 (default: chosen from the file)\"}," +
                   "\"kit\":{\"type\":\"string\",\"enum\":[\"default\",\"808\",\"909\"],\"description\":\"Drum kit for MIDI channel 10 on the studio console\"}," +
                   "\"tracks\":{\"type\":\"array\",\"items\":{\"type\":\"integer\"},\"description\":\"Import only these tracks (1-based numbers as in the report)\"}," +
                   "\"channels\":{\"type\":\"array\",\"items\":{\"type\":\"integer\"},\"description\":\"Import only these MIDI channels (1..16; 10 = drums)\"}," +
                   "\"name\":{\"type\":\"string\",\"description\":\"Song name (default: the file name)\"}", "path"),
            ImportMidi);

        Add("export_midi",
            "Write the notes of the current song as a Standard MIDI File (.mid, format 1, 480 ticks per quarter note) for use in a DAW or notation program: a tempo track plus one track per channel (named after it). " +
            "Each melodic channel gets its own MIDI channel with a General MIDI program guessed from its instrument's name, its volume (CC 7) and pan (CC 10); drum hits go to MIDI channel 10 as General MIDI drum keys; " +
            "note velocity comes from the note's velocity, else its volume. A MIDI file carries no sound: the chip / synth instruments, effects, automation and the loop flag are not exported - use export_audio for audio. " +
            "A relative path is written to the workspace folder (Documents\\ChipTune Studio).",
            Schema("\"path\":{\"type\":\"string\",\"description\":\"Output path ending in .mid (absolute, or relative to the workspace folder)\"}", "path"),
            ExportMidi);

        // Test hooks for the MIDI keyboard path (there is rarely MIDI hardware on a build machine): only registered when
        // the app is started with CHIPTUNE_DEBUG_TOOLS=1, so normal sessions never see them.
        if (Environment.GetEnvironmentVariable("CHIPTUNE_DEBUG_TOOLS") == "1")
        {
            Add("debug_editor", "TEST HOOK: drive the piano-roll editor the way keyboard / menu / toolbar input does and return its state. action: state | channel{index} | select{all|none|fromStep,toStep,minPitch,maxPitch,add} | add{step,pitch,length,volume} | move{dStep,dPitch} | resize{delta} | volume{value} | paste{step?} | marker{step} | loop{from,to} | zoom{stepW,rowH} | scroll{x,y} | scale{root,mode} | command{id} | key{key:'Ctrl+Z'} | render{count}.",
                Schema("\"action\":{\"type\":\"string\"}", "action"),
                a => _w.EditorDebug(a));
            Add("debug_midi_rec", "TEST HOOK: switch step record on / off and optionally set the cursor step.",
                Schema("\"on\":{\"type\":\"boolean\"},\"cursor\":{\"type\":\"integer\"}", "on"),
                a => { _w.SetRecording(Bool(a, "on") == true, Int(a, "cursor")); return new { recording = Bool(a, "on") == true, cursor = _w.RecordCursor }; });
            Add("debug_midi_key", "TEST HOOK: feed one MIDI keyboard event into the app exactly as the MIDI driver callback does (velocity 0 = key up).",
                Schema("\"note\":{\"type\":\"integer\"},\"velocity\":{\"type\":\"integer\"}", "note", "velocity"),
                a => { _w.MidiKey(Int(a, "note") ?? 60, Int(a, "velocity") ?? 0); return new { cursor = _w.RecordCursor, midiInputs = NAudio.Midi.MidiIn.NumberOfDevices }; });
        }
    }
}
