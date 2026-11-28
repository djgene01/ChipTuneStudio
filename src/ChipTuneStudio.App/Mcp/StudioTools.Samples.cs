using System.IO;
using System.Text.Json.Nodes;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App.Mcp;

// User samples: import_sample (a WAV file) and import_soundfont (presets of an .sf2 file) embed the audio in
// instruments of the current song. Tool output never echoes the base64 data: it is shown as "<N bytes>".
public sealed partial class StudioTools
{
    public const long MaxWavBytes = 256L * 1024 * 1024, MaxSoundFontBytes = 768L * 1024 * 1024;

    /// <summary>The instrument as JSON for display: the sample's base64 data is replaced by "&lt;N bytes&gt;".</summary>
    public static JsonObject Shown(Instrument i)
    {
        var node = ToNode(i);
        if (i.Sample is { } s && node["sample"] is JsonObject so)
        {
            so["data"] = SampleData.Placeholder(s.Data);
            so["frames"] = s.Frames;
            so["seconds"] = Math.Round(s.Seconds, 3);
        }
        return node;
    }

    /// <summary>Drop display-only fields of a sample patch ("data": "&lt;N bytes&gt;", frames, seconds) so they never overwrite the real data.</summary>
    public static void StripSampleDisplay(JsonObject patch)
    {
        var key = patch.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, "sample", StringComparison.OrdinalIgnoreCase));
        if (key == null || patch[key] is not JsonObject so) return;
        foreach (var k in so.Select(p => p.Key).ToList())
        {
            bool display = string.Equals(k, "frames", StringComparison.OrdinalIgnoreCase) || string.Equals(k, "seconds", StringComparison.OrdinalIgnoreCase)
                           || (string.Equals(k, "data", StringComparison.OrdinalIgnoreCase) && so[k] is JsonValue v && v.TryGetValue(out string? text) && SampleData.IsPlaceholder(text));
            if (display) so.Remove(k);
        }
    }

    static object SampleInfo(SampleData s) => new
    {
        name = s.Name, rate = s.Rate, rootNote = s.RootNote, frames = s.Frames, seconds = Math.Round(s.Seconds, 3),
        loop = s.LoopStart >= 0, loopStart = s.LoopStart, loopEnd = s.LoopEnd, bytes = (long)s.Frames * 2,
    };

    /// <summary>Channel kind new sample instruments are made for on the current console ("synth", "sample", "dpcm", "adpcm").</summary>
    string SampleKind(List<string> warnings)
    {
        var spec = Con.Channels.FirstOrDefault(c => SampleData.KindPlays(c.Kind));
        if (spec != null) return spec.Kind;
        warnings.Add($"console '{Con.Id}' has no sample channel: sample instruments are silent here (they play on studio, snes, amiga, x68000 ADPCM and NES DPCM)");
        return "synth";
    }

    string FreeName(string baseName)
    {
        baseName = baseName.Trim();
        if (baseName.Length == 0) baseName = "Sample";
        string name = baseName;
        for (int k = 2; Song.FindInstrument(name) != null; k++) name = $"{baseName} {k}";
        return name;
    }

    /// <summary>Undo an import that made the project exceed its sample budget.</summary>
    void CheckSampleBudget(Action rollback)
    {
        if (ProjectIO.FindProblem(Song) is { } problem && problem.Contains("sample frames"))
        {
            rollback();
            throw new ArgumentException("Not imported: " + problem);
        }
    }

    object ImportSample(JsonObject a)
    {
        string path = StudioPaths.Resolve(Str(a, "path") ?? "", ".wav", ".wave");
        if (!File.Exists(path)) throw new FileNotFoundException("WAV file not found: " + path);
        long size = new FileInfo(path).Length;
        if (size > MaxWavBytes) throw new ArgumentException($"'{Path.GetFileName(path)}' is {size / (1024 * 1024)} MB - too large (limit {MaxWavBytes / (1024 * 1024)} MB; a sample can be at most {SampleData.MaxFrames} frames, about 24 s)");
        var o = new SampleImportOptions();
        if (a["rootNote"] != null) o.RootNote = Pitch(a["rootNote"]);
        if (a["loop"] is JsonObject lo)
        {
            o.Loop = true;
            o.LoopStart = Int(lo, "start") ?? 0;
            o.LoopEnd = Int(lo, "end") ?? 0;
            if (o.LoopStart < 0 || o.LoopEnd < 0) throw new ArgumentException("loop.start / loop.end must be frame numbers >= 0 (end 0 = the end of the sample)");
        }
        else if (a["loop"] != null) o.Loop = Bool(a, "loop") ?? throw new ArgumentException("'loop' must be true, false or {start, end} in frames");
        if (Bool(a, "normalize") is bool nz) o.Normalize = nz;
        if (Bool(a, "trim") is bool tr) o.TrimSilence = tr;

        var notes = new List<string>();
        var warnings = new List<string>();
        var sample = WavReader.Import(File.ReadAllBytes(path), Path.GetFileName(path), o, notes);
        Instrument ins;
        Action rollback;
        if (a["id"] != null)
        {
            int id = InstrumentId(a["id"]) ?? throw new ArgumentException("'id' must be an instrument id or name");
            ins = Song.FindInstrument(id) ?? throw new ArgumentException($"No instrument with id {id}");
            var old = ins.Sample;
            ins.Sample = sample;
            if (Str(a, "name") is { Length: > 0 } rename) ins.Name = rename;
            if (Str(a, "for") is { Length: > 0 } kind) ins.For = kind;
            rollback = () => ins.Sample = old;
        }
        else
        {
            if (Song.Instruments.Count >= MaxInstruments) throw new ArgumentException($"A song can hold at most {MaxInstruments} instruments");
            bool drum = Bool(a, "drum") == true;
            ins = new Instrument
            {
                Id = Song.Instruments.Count == 0 ? 1 : Song.Instruments.Max(i => i.Id) + 1,
                Name = FreeName(Str(a, "name") ?? Path.GetFileNameWithoutExtension(path)),
                For = Str(a, "for") is { Length: > 0 } k ? k : SampleKind(warnings),
                Sample = sample, ReleaseMs = sample.LoopStart >= 0 ? 120 : 300,
                DefaultNote = drum ? sample.RootNote : null,
            };
            Song.Instruments.Add(ins);
            rollback = () => Song.Instruments.Remove(ins);
        }
        SongValidator.RepairInstrument(ins);
        CheckSampleBudget(rollback);
        _w.SongEdited();
        warnings.AddRange(EngineNotes($"instrument {ins.Id} "));
        return new { file = path, id = ins.Id, name = ins.Name, @for = ins.For, family = Family(ins), defaultNote = ins.DefaultNote, sample = SampleInfo(sample), notes, warnings };
    }

    object ImportSoundFont(JsonObject a)
    {
        string path = StudioPaths.Resolve(Str(a, "path") ?? "", ".sf2");
        if (!File.Exists(path)) throw new FileNotFoundException("SoundFont file not found: " + path);
        long size = new FileInfo(path).Length;
        if (size > MaxSoundFontBytes) throw new ArgumentException($"'{Path.GetFileName(path)}' is {size / (1024 * 1024)} MB - too large to load (limit {MaxSoundFontBytes / (1024 * 1024)} MB)");
        var sf = SoundFont.Load(path);
        var listing = sf.Presets.Select(p => new { preset = $"{p.Bank}:{p.Program}", name = p.Name, zones = p.Zones, percussion = p.IsDrumKit }).ToList();
        if (Bool(a, "listOnly") == true)
            return new { file = path, soundFont = sf.Name, presetsInFile = listing, imported = Array.Empty<object>(), warnings = Array.Empty<string>() };

        var chosen = new List<SfPreset>();
        if (a["presets"] is JsonArray want && want.Count > 0)
        {
            foreach (var w in want)
            {
                string spec = w is JsonValue v && v.TryGetValue(out string? s) ? s : w?.ToJsonString() ?? "";
                var p = sf.Find(spec) ?? throw new ArgumentException($"No preset '{spec}' in the SoundFont (use a preset name or \"bank:program\"). Presets: {string.Join(", ", listing.Take(60).Select(l => $"{l.preset} {l.name}"))}{(listing.Count > 60 ? ", ..." : "")}");
                if (!chosen.Contains(p)) chosen.Add(p);
            }
        }
        else if (a["presets"] is not (null or JsonArray)) throw new ArgumentException("'presets' must be an array of preset names or \"bank:program\" strings");
        else if (sf.Presets.Count > 16)
            throw new ArgumentException($"The SoundFont has {sf.Presets.Count} presets - name the ones to import with 'presets' (listOnly:true lists them all). First ones: {string.Join(", ", listing.Take(40).Select(l => $"{l.preset} {l.name}"))} ...");
        else chosen.AddRange(sf.Presets);

        int key = a["key"] != null ? Pitch(a["key"]) : 60;
        string prefix = Str(a, "prefix") ?? "";
        var warnings = new List<string>();
        var notes = new List<string>();
        string kind = Str(a, "for") is { Length: > 0 } k ? k : SampleKind(warnings);
        var added = new List<Instrument>();
        var imported = new List<object>();
        int nextId = Song.Instruments.Count == 0 ? 1 : Song.Instruments.Max(i => i.Id) + 1;
        foreach (var p in chosen)
        {
            List<Instrument> made;
            try { made = sf.Import(p, kind, key, 64, notes); }
            catch (InvalidDataException e) { warnings.Add($"{p.Name}: {e.Message}"); continue; }
            if (Song.Instruments.Count + made.Count > MaxInstruments) { warnings.Add($"{p.Name}: not imported - a song can hold at most {MaxInstruments} instruments"); break; }
            foreach (var ins in made)
            {
                ins.Id = nextId++;
                ins.Name = FreeName(prefix + ins.Name);
                SongValidator.RepairInstrument(ins);
                Song.Instruments.Add(ins);
                added.Add(ins);
                imported.Add(new { id = ins.Id, name = ins.Name, preset = $"{p.Bank}:{p.Program}", defaultNote = ins.DefaultNote, sample = SampleInfo(ins.Sample!) });
            }
        }
        CheckSampleBudget(() => { foreach (var ins in added) Song.Instruments.Remove(ins); });
        if (added.Count > 0) _w.SongEdited();
        return new { file = path, soundFont = sf.Name, presetsInFile = sf.Presets.Count, imported, notes, warnings };
    }

    void RegisterSamples()
    {
        Add("import_sample",
            "Load a WAV file the user has on disk as an instrument of the current song: the audio is embedded in the instrument ('sample' block: 16-bit mono PCM), so the project stays self-contained. " +
            "Reads PCM 8/16/24/32-bit and float WAV, mono or stereo (mixed to mono); rates above 44.1 kHz are resampled; at most about 24 s (" + SampleData.MaxFrames + " frames) per sample. " +
            "rootNote = the note at which the recording plays at its own pitch (default: the file's root key if it has one, else C4) - other notes re-pitch it. " +
            "loop: true loops (the file's loop points if it has a 'smpl' chunk, else the whole sample), false plays it once, {start, end} sets loop points in frames (end 0 = end of the sample); default: the file's own loop, else one-shot. " +
            "A one-shot sample ends the note when it has played; a looped one sustains for the note length. drum:true gives it a defaultNote (= rootNote) so it behaves as a drum of the kit. " +
            "id replaces the sample of an existing instrument (keeping its envelope, filter ...); without id a new instrument is created. " +
            "The sample plays on every track of the 'studio' console (through the instrument's ADSR, filter, glide, vibrato; a dx / drum / analog block on the same instrument overrides it) and on the sample channels of snes, amiga, x68000 (ADPCM) and nes (DPCM), with that chip's sound. " +
            "normalize (default true) scales the peak to 90 %; trim (default true) removes trailing silence of one-shots. The base64 audio is never echoed back: tool results and the instrument JSON show \"<N bytes>\" " +
            "(sending that placeholder back in upsert_instrument keeps the stored audio). A relative path is looked up in the workspace folder (Documents\\ChipTune Studio). " +
            "Example: {\"path\":\"C:\\\\Users\\\\me\\\\Samples\\\\cello-C3.wav\",\"name\":\"Cello\",\"rootNote\":\"C3\",\"loop\":true}.",
            Schema("\"path\":{\"type\":\"string\",\"description\":\"Path of the .wav file (absolute, or relative to the workspace folder)\"}," +
                   "\"name\":{\"type\":\"string\",\"description\":\"Instrument name (default: the file name)\"}," +
                   "\"rootNote\":{\"type\":[\"string\",\"integer\"],\"description\":\"Note the recording was played at: name (C4) or MIDI number (default: from the file, else C4)\"}," +
                   "\"loop\":{\"type\":[\"boolean\",\"object\"],\"description\":\"true / false, or {start, end} loop points in frames\"}," +
                   "\"drum\":{\"type\":\"boolean\",\"description\":\"Make it a drum: defaultNote = rootNote\"}," +
                   "\"id\":{\"type\":[\"integer\",\"string\"],\"description\":\"Existing instrument (id or name) whose sample is replaced\"}," +
                   "\"for\":{\"type\":\"string\",\"description\":\"Channel kind (default: the console's sample kind - synth on studio, sample on snes / amiga, dpcm on nes, adpcm on x68000)\"}," +
                   "\"normalize\":{\"type\":\"boolean\",\"description\":\"Scale the peak to 90 % (default true)\"}," +
                   "\"trim\":{\"type\":\"boolean\",\"description\":\"Remove trailing silence of a one-shot (default true)\"}", "path"),
            ImportSample);

        Add("import_soundfont",
            "Import presets of a SoundFont 2 file (.sf2) the user has on disk as instruments with embedded samples. listOnly:true lists the presets (\"bank:program\", name, zones, percussion). " +
            "presets selects what to import: preset names (case-insensitive, a prefix is enough) or \"bank:program\" strings; a SoundFont with more than 16 presets needs this list. " +
            "A melodic preset becomes ONE instrument: this engine plays one sample per instrument, so only the key zone around 'key' (default C4) is taken, with its root key, tuning, loop and volume envelope (as ADSR) - " +
            "notes far from that key sound re-pitched (import the preset again with another key and a prefix for a second range). A percussion preset (bank 128) becomes one drum instrument per key, each with defaultNote = that key (at most 64). " +
            "Of stereo sample pairs the left / mono sample is used; SoundFont filters, LFOs and modulators are not imported; compressed .sf3 files are not supported. " +
            "prefix is put in front of the instrument names; existing names get a number appended. Returns ids, names and sample sizes ('notes' say what was simplified). " +
            "A relative path is looked up in the workspace folder. Example: {\"path\":\"C:\\\\Soundfonts\\\\GeneralUser.sf2\",\"presets\":[\"0:0\",\"Strings\",\"128:0\"],\"prefix\":\"SF \"}.",
            Schema("\"path\":{\"type\":\"string\",\"description\":\"Path of the .sf2 file (absolute, or relative to the workspace folder)\"}," +
                   "\"presets\":{\"type\":\"array\",\"items\":{\"type\":\"string\"},\"description\":\"Preset names or \\\"bank:program\\\" strings (default: all, if the file has at most 16)\"}," +
                   "\"listOnly\":{\"type\":\"boolean\",\"description\":\"Only list the presets, import nothing\"}," +
                   "\"key\":{\"type\":[\"string\",\"integer\"],\"description\":\"Reference key for melodic presets: the key zone covering it is imported (default C4)\"}," +
                   "\"prefix\":{\"type\":\"string\",\"description\":\"Text put in front of the instrument names\"}," +
                   "\"for\":{\"type\":\"string\",\"description\":\"Channel kind (default: the console's sample kind)\"}", "path"),
            ImportSoundFont);
    }
}
