using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using ChipTuneStudio.App.Audio;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App.Mcp;

/// <summary>
/// The MCP tool set: everything Claude can do to the studio.
/// Ordinary tools run on the UI thread (they only touch the song model). "Background" tools (Python, audio export)
/// run on the calling request thread and marshal the few UI interactions themselves, so the window never freezes.
/// </summary>
public sealed partial class StudioTools
{
    sealed record Tool(string Name, string Description, JsonObject Schema, Func<JsonObject, object?> Run, bool Background);

    readonly MainWindow _w;
    readonly List<Tool> _tools = new();

    Song Song => _w.Song;
    ConsoleTemplate Con => _w.Console;

    public StudioTools(MainWindow window)
    {
        _w = window;
        Register();
    }

    // ------------------------------------------------------------------ protocol glue

    public JsonObject List()
    {
        var arr = new JsonArray();
        foreach (var t in _tools)
            arr.Add(new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = t.Schema.DeepClone() });
        return new JsonObject { ["tools"] = arr };
    }

    public JsonObject Call(JsonObject? prm)
    {
        string name = prm?["name"]?.GetValue<string>() ?? "";
        var args = prm?["arguments"] as JsonObject ?? new JsonObject();
        var tool = _tools.FirstOrDefault(t => t.Name == name);
        if (tool == null) return Result($"Unknown tool '{name}'", true);
        try
        {
            object? r = tool.Background ? tool.Run(args) : _w.Dispatcher.Invoke(() => _w.RunTool(name, () => tool.Run(args)));
            string text = r as string ?? JsonSerializer.Serialize(r, Pretty);
            return Result(text, false);
        }
        catch (Exception ex)
        {
            return Result("Error: " + ex.Message, true);
        }
    }

    static JsonObject Result(string text, bool isError) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = isError,
    };

    T Ui<T>(Func<T> f) => _w.Dispatcher.Invoke(f);

    // ------------------------------------------------------------------ schema + argument helpers

    static JsonObject Schema(string propertiesJson, params string[] required)
    {
        var o = new JsonObject { ["type"] = "object", ["properties"] = JsonNode.Parse("{" + propertiesJson + "}") };
        if (required.Length > 0) o["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray());
        return o;
    }

    const string ChannelProp = "\"channel\":{\"description\":\"Channel index (0-based) or channel name\",\"type\":[\"integer\",\"string\"]}";

    const string ExportProps =
        "\"bitrateKbps\":{\"type\":\"integer\",\"description\":\"MP3 bitrate 32..320 (default 192); ignored for WAV\"}," +
        "\"loops\":{\"type\":\"integer\",\"description\":\"Play the song this many times back to back, 1..100 (default 1); the whole file may be at most 60 minutes long\"}," +
        "\"tailSeconds\":{\"type\":\"number\",\"description\":\"Extra time after the last step for releases/echo to ring out, 0..60 (default 1.5)\"}";

    static int? Int(JsonObject a, string k)
    {
        if (a[k] is not JsonValue v) return null;
        if (v.TryGetValue(out int i)) return i;
        if (v.TryGetValue(out double d)) return (int)Math.Round(d);
        if (v.TryGetValue(out string? s) && int.TryParse(s, out int p)) return p;
        return null;
    }

    static double? Num(JsonObject a, string k)
    {
        if (a[k] is not JsonValue v) return null;
        if (!v.TryGetValue(out double d) &&
            !(v.TryGetValue(out string? s) && double.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out d))) return null;
        // "NaN" / "Infinity" parse as doubles, but must never reach the song (they cannot be saved, cloned or rendered)
        if (!double.IsFinite(d)) throw new ArgumentException($"'{k}' must be a finite number");
        return d;
    }

    static string? Str(JsonObject a, string k) => a[k] is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    static bool? Bool(JsonObject a, string k) => a[k] is JsonValue v && v.TryGetValue(out bool b) ? b : null;

    int ChannelIndex(JsonObject a, string key = "channel")
    {
        if (a[key] == null) throw new ArgumentException($"'{key}' is required");
        if (Int(a, key) is { } i)
        {
            if (i < 0 || i >= Song.Channels.Count) throw new ArgumentException($"Channel index {i} out of range 0..{Song.Channels.Count - 1}");
            return i;
        }
        string name = Str(a, key) ?? "";
        int idx = Song.Channels.FindIndex(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) throw new ArgumentException($"No channel named '{name}'. Channels: {string.Join(", ", Song.Channels.Select(c => c.Name))}");
        return idx;
    }

    int? InstrumentId(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue(out int id))
            return Song.FindInstrument(id)?.Id ?? throw new ArgumentException($"No instrument with id {id}");
        if (v.TryGetValue(out string? s) && s != null)
        {
            if (int.TryParse(s, out int pid) && Song.FindInstrument(pid) != null) return pid;
            return Song.FindInstrument(s)?.Id ?? throw new ArgumentException($"No instrument named '{s}'");
        }
        return null;
    }

    static int Pitch(JsonNode? node)
    {
        if (node is JsonValue v)
        {
            if (v.TryGetValue(out int midi) && midi is >= 0 and <= 127) return midi;
            if (v.TryGetValue(out string? s) && s != null && Music.TryParseNote(s, out int m)) return m;
        }
        throw new ArgumentException($"Invalid note '{node?.ToJsonString()}': use a name like C4, F#3, Bb5 or a MIDI number 0..127");
    }

    ChannelSpec? Spec(int channel) => channel >= 0 && channel < Con.ChannelCount(Song) ? Con.SpecOf(Song, channel) : null;

    /// <summary>How many notes the channel can sound at once (1 on classic chip channels).</summary>
    int Poly(int channel) => Math.Max(1, Spec(channel)?.Polyphony ?? 1);

    void CheckRange(int channel, int pitch, HashSet<string> warnings)
    {
        if (Spec(channel) is { } s && (pitch < s.MinNote || pitch > s.MaxNote))
            warnings.Add($"{Music.NoteName(pitch)} is outside the playable range of '{s.Name}' ({Music.NoteName(s.MinNote)}..{Music.NoteName(s.MaxNote)}); the chip will clamp it");
    }

    void CheckPolyphony(int channel, HashSet<string> warnings)
    {
        int poly = Poly(channel);
        if (poly <= 1) return;
        int most = SongValidator.MaxSimultaneous(Song.Channels[channel].Notes);
        if (most > poly)
            warnings.Add($"'{Song.Channels[channel].Name}' now has up to {most} notes sounding at once but its polyphony is {poly}; surplus notes that start together are dropped (highest first), otherwise the voice that ended earliest is reused");
    }

    string? ExtendIfNeeded(int endStep)
    {
        if (endStep <= Song.LengthSteps) return null;
        Song.LengthSteps = Math.Min(endStep, SongValidator.MaxSteps);
        return $"Song length extended to {Song.LengthSteps} steps";
    }

    object NoteView(Note n) => new
    {
        step = n.Step, note = Music.NoteName(n.Pitch), length = n.Length, volume = n.Volume,
        instrument = n.Instrument is { } id ? Song.FindInstrument(id)?.Name ?? id.ToString() : null,
        velocity = n.Velocity, pan = n.Pan,
    };

    object ConsoleView(ConsoleTemplate c, bool detail) => detail
        ? new
        {
            id = c.Id, name = c.Name, chip = c.Chip, era = c.Era, year = c.Year, description = c.Description,
            stereo = c.Stereo, echo = c.HasEcho, defaultBpm = c.DefaultBpm,
            synthFeatures = c.SupportsSynthFeatures,
            synthFeatureNote = c.SupportsSynthFeatures
                ? "This console implements the synth features: instrument filter (including a Moog-style 'ladder') / distortion (waveshaper, bit crusher, sample-rate reducer) / unison / subLevel / glideMs / dx (6-operator DX7-style FM) / analog (up to 3 oscillators, sync, ring, noise) / drum (808 / 909 style drum machine) and wave 'supersaw' (upsert_instrument), " +
                  "note velocity / pan (add_notes, write_sequence), cutoff / resonance / pitchBend automation (set_automation), plus song effects (set_effects), sends / sidechain ducking / EQ (set_channel) " +
                  "and mix analysis (analyze_mix). Its instrument set has 'DX ...' FM presets, analog presets and '808 ...' / '909 ...' drum-machine kits (list_instruments family dx / analog / drums). 'synthFeatureReference' lists every field and range; " +
                  "load_example studio-synth opens a showcase that uses all of it."
                : "Authentic chip: instrument filter / distortion / unison / subLevel / glideMs / dx / analog / drum, note velocity / pan and cutoff / resonance / pitchBend automation are IGNORED here (studio console only). " +
                  "Song effects (set_effects), channel sends / ducking / EQ (set_channel) and volume / pan / send automation (set_automation) do work on every console, but are not authentic to the hardware.",
            synthFeatureReference = c.SupportsSynthFeatures ? SynthReference.Value : null,
            channels = c.Channels.Select((s, i) => new
            {
                index = i, name = s.Name, kind = s.Kind, suggestedRole = s.Role, defaultInstrument = s.DefaultInstrument,
                lowestNote = Music.NoteName(s.MinNote), highestNote = Music.NoteName(s.MaxNote),
                polyphony = s.Polyphony, fixedPan = s.FixedPan,
            }),
            composingTips = c.Tips,
        }
        : new
        {
            id = c.Id, name = c.Name, chip = c.Chip, era = c.Era, year = c.Year, description = c.Description, channels = c.Channels.Length,
            polyphony = c.Channels.Length == 0 ? 1 : c.Channels.Max(s => s.Polyphony),
            synthFeatures = c.SupportsSynthFeatures,
        };

    object SongView() => new
    {
        name = Song.Name, console = Song.ConsoleId, consoleName = Con.Name, bpm = Song.Bpm, stepsPerBeat = Song.StepsPerBeat,
        lengthSteps = Song.LengthSteps, durationSeconds = Math.Round(Song.DurationSeconds, 2), loop = Song.Loop,
        echo = Con.HasEcho ? Song.EchoEnabled : (bool?)null, projectPath = _w.ProjectPath,
        hasScript = !string.IsNullOrWhiteSpace(Song.Script),
        channels = Song.Channels.Select((c, i) => new
        {
            index = i, name = c.Name, kind = Spec(i)?.Kind, role = Spec(i)?.Role, polyphony = Poly(i), added = TrackOps.IsExtra(Con, i) ? true : (bool?)null,
            instrument = Song.FindInstrument(c.Instrument)?.ToString(), volume = c.Volume, pan = c.Pan, muted = c.Muted,
            noteCount = c.Notes.Count, lastUsedStep = c.Notes.Count > 0 ? c.Notes.Max(n => n.End) : 0,
            // synth extras, only when set
            reverbSend = c.ReverbSend > 0 ? c.ReverbSend : (double?)null,
            delaySend = c.DelaySend > 0 ? c.DelaySend : (double?)null,
            chorusSend = c.ChorusSend > 0 ? c.ChorusSend : (double?)null,
            duck = c.Duck, eq = c.Eq,
            automation = c.Automation is { Count: > 0 } lanes ? lanes.Select(l => l.Param) : null,
        }),
        fx = Song.Fx,
        automation = Song.Automation is { Count: > 0 } songLanes ? songLanes.Select(l => l.Param) : null,
        synthFeatures = Con.SupportsSynthFeatures,
        instruments = Song.Instruments.Select(i => new { id = i.Id, name = i.Name, @for = i.For, family = Family(i) }),
    };

    // ------------------------------------------------------------------ tools

    void Add(string name, string description, JsonObject schema, Func<JsonObject, object?> run) =>
        _tools.Add(new Tool(name, description, schema, run, false));

    /// <summary>A tool that must not block the UI thread: it runs on the request thread.</summary>
    void AddBackground(string name, string description, JsonObject schema, Func<JsonObject, object?> run) =>
        _tools.Add(new Tool(name, description, schema, run, true));

    void Register()
    {
        Add("list_consoles",
            "List the console templates a song can be created for: 11 emulated retro sound chips (8-bit and 16-bit, one note per channel) plus 'studio', " +
            "a free-form polyphonic console (12 stereo tracks, 8 notes each, any instrument on any track; a song can add tracks up to 32 with add_channel and raise a track's notes-at-once up to 32 with set_channel polyphony) for full arrangements with chords. 'polyphony' is the most notes one channel can play at once. " +
            "'synthFeatures' is true for the console whose instruments support filters, unison, DX7-style FM, note velocity and filter automation (only 'studio'); effects, sends and ducking work on all of them.",
            Schema(""),
            _ => Consoles.All.Select(c => ConsoleView(c, false)));

        Add("get_console_info",
            "Detailed info for a console template: its sound chip, each channel's kind, playable note range and polyphony (simultaneous notes; 1 = monophonic), hardware limits and composing tips. " +
            "Call this before composing. Defaults to the current song's console. 'synthFeatures' / 'synthFeatureNote' say which of the synth features (filters, unison, DX FM, velocity, automation, effects) " +
            "the console supports; for 'studio' the result also carries 'synthFeatureReference' with every field, range and the 32 DX algorithms.",
            Schema("\"console\":{\"type\":\"string\",\"description\":\"Console id from list_consoles (default: current song's console)\"}"),
            a => ConsoleView(Str(a, "console") is { } id ? Consoles.Get(id) : Con, true));

        Add("new_song",
            "Create a new song from a console template, replacing the song currently open in the studio (unsaved changes are lost). The song starts empty with the console's channels and default instrument set.",
            Schema("\"console\":{\"type\":\"string\",\"description\":\"Console id, e.g. nes, gb, sms, smsfm, c64, snes, genesis, adlib, opl3, x68000, or studio (polyphonic)\"}," +
                   "\"name\":{\"type\":\"string\"},\"bpm\":{\"type\":\"number\"}," +
                   "\"stepsPerBeat\":{\"type\":\"integer\",\"description\":\"Grid resolution, default 4 (16th notes)\"}," +
                   "\"lengthSteps\":{\"type\":\"integer\",\"description\":\"Song length in steps, default 64 (4 bars of 4/4)\"}," +
                   "\"demo\":{\"type\":\"boolean\",\"description\":\"Fill with a short built-in demo tune\"}", "console"),
            a =>
            {
                var con = Consoles.Get(Str(a, "console") ?? "");
                var s = con.CreateSong(Str(a, "name"));
                if (Num(a, "bpm") is { } bpm) s.Bpm = Math.Clamp(bpm, 20, SongValidator.MaxBpm);
                if (Int(a, "stepsPerBeat") is { } spb) s.StepsPerBeat = Math.Clamp(spb, 1, SongValidator.MaxStepsPerBeat);
                if (Int(a, "lengthSteps") is { } len) s.LengthSteps = Math.Clamp(len, 1, SongValidator.MaxSteps);
                if (Bool(a, "demo") == true) DemoSong.Fill(s, con);
                _w.LoadSong(s, null);
                return SongView();
            });

        Add("get_song",
            "Overview of the current song: tempo, length, channels (with instrument, volume, polyphony, note counts, and - when set - reverbSend / delaySend / chorusSend, duck, eq and the names of automated params), " +
            "fx (the song effects, absent when none; details with get_effects), automation (song-level automated params; details with get_automation), " +
            "the instrument list (id, name, family chip / dx / analog / drums) and hasScript (whether a Python script generated it - read it with get_script).",
            Schema(""),
            _ => SongView());

        Add("set_song_properties",
            "Change song-level settings. Only the supplied fields change.",
            Schema("\"name\":{\"type\":\"string\"},\"bpm\":{\"type\":\"number\"},\"stepsPerBeat\":{\"type\":\"integer\"}," +
                   "\"lengthSteps\":{\"type\":\"integer\",\"description\":\"Notes beyond the new length are kept but not played\"}," +
                   "\"loop\":{\"type\":\"boolean\"},\"echo\":{\"type\":\"boolean\",\"description\":\"Echo on/off (SNES and studio consoles)\"}"),
            a =>
            {
                if (Str(a, "name") is { } n) Song.Name = n;
                if (Num(a, "bpm") is { } bpm) Song.Bpm = Math.Clamp(bpm, 20, SongValidator.MaxBpm);
                if (Int(a, "stepsPerBeat") is { } spb) Song.StepsPerBeat = Math.Clamp(spb, 1, SongValidator.MaxStepsPerBeat);
                if (Int(a, "lengthSteps") is { } len) Song.LengthSteps = Math.Clamp(len, 1, SongValidator.MaxSteps);
                if (Bool(a, "loop") is { } loop) Song.Loop = loop;
                if (Bool(a, "echo") is { } echo) Song.EchoEnabled = echo;
                _w.SongEdited();
                return SongView();
            });

        Add("set_channel",
            "Change a channel's mixer settings; only the supplied fields change. name (rename), polyphony (studio console only: notes the track plays at once, 1..32, null = the usual 8), instrument (id or name), volume (0..1 is the normal range; above 1 boosts a quiet track, max 8), pan (-1 left .. 1 right; ignored on mono consoles and fixed-pan channels), muted. " +
            "Effect sends (post-fader, 0..1, default 0): reverbSend, delaySend, chorusSend - they feed the song effects, which must exist (set_effects) or the send is ignored (a warning says so). " +
            "duck = sidechain ducking: {source: channel name or index of the trigger (e.g. the kick track; must be another channel), depth 0..1 (default 0.6 = dips to 40 %), attackMs (default 5), releaseMs (default 180)}; " +
            "the source's pre-fader signal is used, so a source with volume 0 still triggers (ghost kick), a muted one does not; duck:null removes it. " +
            "eq = {lowCutHz, highCutHz (12 dB/oct, 0 = off), lowShelfDb, highShelfDb (-24..24), lowShelfHz (default 200), highShelfHz (default 4000)}; eq:null removes it. " +
            "duck and eq are merge-patched (give only the fields to change). Sends, ducking and EQ work on every console (not authentic on the classic chips). " +
            "Example: {\"channel\":\"Pad\",\"reverbSend\":0.4,\"duck\":{\"source\":\"Drums\",\"depth\":0.7},\"eq\":{\"lowCutHz\":180}}.",
            Schema(ChannelProp + ",\"instrument\":{\"type\":[\"integer\",\"string\"],\"description\":\"Instrument id or name\"}," +
                   "\"name\":{\"type\":\"string\",\"description\":\"New channel name\"},\"polyphony\":{\"type\":[\"integer\",\"null\"],\"description\":\"Studio console: notes at once 1..32 (null = 8)\"}," +
                   "\"volume\":{\"type\":\"number\",\"description\":\"0..1 (above 1 = boost, max 8)\"},\"pan\":{\"type\":\"number\",\"description\":\"-1..1\"},\"muted\":{\"type\":\"boolean\"}," +
                   "\"reverbSend\":{\"type\":\"number\",\"description\":\"0..1 into the song reverb\"}," +
                   "\"delaySend\":{\"type\":\"number\",\"description\":\"0..1 into the song delay\"}," +
                   "\"chorusSend\":{\"type\":\"number\",\"description\":\"0..1 into the song chorus\"}," +
                   "\"duck\":{\"type\":[\"object\",\"null\"],\"description\":\"{source, depth, attackMs, releaseMs} or null to remove\"}," +
                   "\"eq\":{\"type\":[\"object\",\"null\"],\"description\":\"{lowCutHz, highCutHz, lowShelfDb, highShelfDb, lowShelfHz, highShelfHz} or null to remove\"}", "channel"),
            SetChannel);

        Add("get_notes",
            "Read the notes on a channel, optionally limited to a step range. On polyphonic channels several notes can share a step (chords).",
            Schema(ChannelProp + ",\"fromStep\":{\"type\":\"integer\"},\"toStep\":{\"type\":\"integer\",\"description\":\"Exclusive\"}", "channel"),
            a =>
            {
                int ci = ChannelIndex(a);
                var ch = Song.Channels[ci];
                int from = Int(a, "fromStep") ?? 0, to = Int(a, "toStep") ?? int.MaxValue;
                return new
                {
                    channel = ch.Name, polyphony = Poly(ci), defaultInstrument = Song.FindInstrument(ch.Instrument)?.ToString(),
                    notes = ch.Notes.Where(n => n.End > from && n.Step < to).OrderBy(n => n.Step).ThenBy(n => n.Pitch).Select(NoteView),
                };
            });

        Add("write_sequence",
            "Write a melody/pattern onto a channel using compact text notation - the fastest way to compose with the direct tools. " +
            "Tokens are separated by spaces and placed one after another starting at startStep. Token format: NOTE[:LENGTH][:vVOLUME][:iINSTRUMENT_ID][:velVELOCITY][:panPAN]. " +
            "NOTE is a pitch like C4, F#3, Bb5, or R (also - or .) for a rest. LENGTH is in steps (default 1). " +
            ":vN is the loudness 0..15. :velN is the key velocity 0..127 (studio console only; it does not change loudness - it drives the instrument's filter.velocityAmount and the DX operators' velocity sensitivity, " +
            "i.e. brightness; without it velocity follows the volume) and :panX a per-note pan offset -1..1 (studio only), e.g. \"C4:2:vel40 E4:2:vel127:pan-0.5\". " +
            "Example for one 4/4 bar at 4 steps/beat: \"E5:4 G5:2 A5:2 R:2 C6:2:v10 B5:4\". Drums example: \"D4:1:i12 R:1 C7:1:i9 R:1 G5:1:i11 R:3\". '|' may be used as a visual bar separator. " +
            "CHORDS: on polyphonic channels (polyphony > 1, i.e. the 'studio' console) a token may be a chord in brackets, all notes starting together: \"[C4 E4 G4]:8 [F3 A3 C4 E4]:8:v11\" (C4+E4+G4:8 also works). " +
            "Classic chip channels are monophonic (polyphony 1): a chord token there is an error - use an arpeggio instrument or spread the notes over channels. " +
            "By default the covered step range is cleared first. The song is extended automatically if the sequence runs past its end.",
            Schema(ChannelProp + ",\"startStep\":{\"type\":\"integer\",\"description\":\"Default 0\"}," +
                   "\"sequence\":{\"type\":\"string\"}," +
                   "\"repeat\":{\"type\":\"integer\",\"description\":\"Write the sequence this many times back to back (default 1)\"}," +
                   "\"volume\":{\"type\":\"integer\",\"description\":\"Default note volume 0..15 (default 15)\"}," +
                   "\"velocity\":{\"type\":\"integer\",\"description\":\"Default key velocity 0..127 for every note (studio console; default: derived from the volume)\"}," +
                   "\"pan\":{\"type\":\"number\",\"description\":\"Default per-note pan offset -1..1 (studio console; default none)\"}," +
                   "\"instrument\":{\"type\":[\"integer\",\"string\"],\"description\":\"Instrument override applied to every note (default: the channel's instrument)\"}," +
                   "\"transpose\":{\"type\":\"integer\",\"description\":\"Semitones to shift all notes\"}," +
                   "\"clearRange\":{\"type\":\"boolean\",\"description\":\"Clear existing notes in the covered range first (default true). Set false to layer onto a polyphonic channel.\"}",
                "channel", "sequence"),
            WriteSequence);

        Add("add_notes",
            "Add individual notes to a channel at explicit step positions. On a monophonic channel (polyphony 1) existing notes that a new note overlaps are trimmed or replaced. " +
            "On a polyphonic channel overlapping notes are kept, so notes sharing a step form a chord; only an overlapping note of the same pitch is replaced. " +
            "Optional per note on the studio console: velocity 0..127 (key velocity: drives filter.velocityAmount and DX velocity sensitivity = brightness, not loudness; default follows volume) " +
            "and pan -1..1 (offset to the track pan). Example: {\"channel\":\"Keys\",\"notes\":[{\"step\":0,\"note\":\"C4\",\"length\":4,\"velocity\":50},{\"step\":4,\"note\":\"G4\",\"length\":4,\"velocity\":120,\"pan\":0.4}]}.",
            Schema(ChannelProp + ",\"notes\":{\"type\":\"array\",\"items\":{\"type\":\"object\",\"properties\":{" +
                   "\"step\":{\"type\":\"integer\"},\"note\":{\"type\":[\"string\",\"integer\"],\"description\":\"Name like C4 or MIDI number\"}," +
                   "\"length\":{\"type\":\"integer\",\"description\":\"Steps, default 1\"},\"volume\":{\"type\":\"integer\",\"description\":\"0..15, default 15\"}," +
                   "\"velocity\":{\"type\":\"integer\",\"description\":\"Key velocity 0..127 (studio console only)\"}," +
                   "\"pan\":{\"type\":\"number\",\"description\":\"Pan offset -1..1 (studio console only)\"}," +
                   "\"instrument\":{\"type\":[\"integer\",\"string\"],\"description\":\"Optional per-note instrument id or name\"}}," +
                   "\"required\":[\"step\",\"note\"]}}", "channel", "notes"),
            a =>
            {
                int ci = ChannelIndex(a);
                var ch = Song.Channels[ci];
                int poly = Poly(ci);
                if (a["notes"] is not JsonArray arr) throw new ArgumentException("'notes' must be an array");
                var warnings = new HashSet<string>();
                int end = 0;
                // parse and check everything first, so a bad note leaves the channel untouched
                var notes = new List<Note>();
                foreach (var item in arr)
                {
                    if (item is not JsonObject o) continue;
                    int step = Math.Clamp(Int(o, "step") ?? throw new ArgumentException("note.step is required"), 0, SongValidator.MaxSteps - 1);
                    int length = Math.Max(1, Int(o, "length") ?? 1);
                    if (length > SongValidator.MaxSteps - step)
                        throw new ArgumentException($"The note at step {step} with length {length} would end past step {SongValidator.MaxSteps}, the longest a song can be");
                    notes.Add(new Note
                    {
                        Step = step,
                        Pitch = Pitch(o["note"]),
                        Length = length,
                        Volume = Math.Clamp(Int(o, "volume") ?? 15, 0, 15),
                        Instrument = InstrumentId(o["instrument"]),
                        Velocity = Int(o, "velocity") is { } vel ? Math.Clamp(vel, 0, 127) : null,
                        Pan = Num(o, "pan") is { } pan ? Math.Clamp(pan, -1, 1) : null,
                    });
                }
                if (!Con.SupportsSynthFeatures && notes.Any(n => n.Velocity != null || n.Pan != null))
                    warnings.Add($"note velocity / pan are ignored on console '{Con.Id}' (studio console only)");
                foreach (var n in notes)
                {
                    CheckRange(ci, n.Pitch, warnings);
                    ch.Place(n, poly);
                    end = Math.Max(end, n.End);
                }
                if (ExtendIfNeeded(end) is { } w) warnings.Add(w);
                CheckPolyphony(ci, warnings);
                _w.SongEdited();
                return new { channel = ch.Name, added = arr.Count, totalNotes = ch.Notes.Count, warnings };
            });

        Add("clear_notes",
            "Delete notes. Without 'channel' all channels are cleared; fromStep/toStep limit the range (notes starting inside it are removed).",
            Schema(ChannelProp + ",\"fromStep\":{\"type\":\"integer\"},\"toStep\":{\"type\":\"integer\",\"description\":\"Exclusive\"}"),
            a =>
            {
                int from = Int(a, "fromStep") ?? 0, to = Int(a, "toStep") ?? int.MaxValue;
                var targets = a["channel"] != null ? new List<Channel> { Song.Channels[ChannelIndex(a)] } : Song.Channels;
                int removed = targets.Sum(ch => ch.Notes.RemoveAll(n => n.Step >= from && n.Step < to));
                _w.SongEdited();
                return new { removed };
            });

        Add("transpose_notes",
            "Shift the pitch of notes on a channel by a number of semitones, optionally only within a step range.",
            Schema(ChannelProp + ",\"semitones\":{\"type\":\"integer\"},\"fromStep\":{\"type\":\"integer\"},\"toStep\":{\"type\":\"integer\"}", "channel", "semitones"),
            a =>
            {
                int ci = ChannelIndex(a);
                var ch = Song.Channels[ci];
                int poly = Poly(ci);
                int semis = Int(a, "semitones") ?? 0, from = Int(a, "fromStep") ?? 0, to = Int(a, "toStep") ?? int.MaxValue;
                var warnings = new HashSet<string>();
                var moved = ch.Notes.Where(n => n.Step >= from && n.Step < to).ToList();
                foreach (var n in moved)
                {
                    n.Pitch = Math.Clamp(n.Pitch + semis, 0, 127);
                    CheckRange(ci, n.Pitch, warnings);
                }
                // A partial-range transpose on a polyphonic channel can land on notes of the same pitch outside the range: resolve them.
                if (poly > 1 && moved.Count != ch.Notes.Count)
                    foreach (var n in moved)
                        if (ch.Notes.Contains(n)) ch.Place(n, poly);
                _w.SongEdited();
                return new { transposed = moved.Count, warnings };
            });

        Add("copy_notes",
            "Copy a step range of notes to another position and/or channel, optionally repeated and transposed. Useful for looping a bar or building a harmony/echo line. " +
            "The destination range is cleared first. Copying chords onto a monophonic channel keeps only one note per step (a warning says so).",
            Schema("\"fromChannel\":{\"type\":[\"integer\",\"string\"]},\"fromStep\":{\"type\":\"integer\"},\"toStep\":{\"type\":\"integer\",\"description\":\"Exclusive end of the source range\"}," +
                   "\"toChannel\":{\"type\":[\"integer\",\"string\"],\"description\":\"Default: same channel\"},\"destStep\":{\"type\":\"integer\"}," +
                   "\"repeat\":{\"type\":\"integer\",\"description\":\"Number of back-to-back copies (default 1)\"},\"transpose\":{\"type\":\"integer\"}," +
                   "\"volume\":{\"type\":\"integer\",\"description\":\"Override volume 0..15 of the copies\"}",
                "fromChannel", "fromStep", "toStep", "destStep"),
            a =>
            {
                int src = ChannelIndex(a, "fromChannel");
                int dst = a["toChannel"] != null ? ChannelIndex(a, "toChannel") : src;
                int from = Int(a, "fromStep") ?? 0, to = Int(a, "toStep") ?? 0, dest = Math.Max(0, Int(a, "destStep") ?? 0);
                if (to <= from) throw new ArgumentException("toStep must be greater than fromStep");
                int repeat = Math.Clamp(Int(a, "repeat") ?? 1, 1, 256), tr = Int(a, "transpose") ?? 0, span = to - from;
                if ((long)dest + (long)span * repeat > SongValidator.MaxSteps) throw new ArgumentException($"The copies would run past step {SongValidator.MaxSteps}");
                int? vol = Int(a, "volume");
                var source = Song.Channels[src].Notes.Where(n => n.Step >= from && n.Step < to)
                    .Select(n => (n.Step, n.Length, n.Pitch, n.Volume, n.Instrument, n.Velocity, n.Pan)).ToList();
                var target = Song.Channels[dst];
                int poly = Poly(dst);
                var warnings = new HashSet<string>();
                if (poly <= 1 && source.GroupBy(n => n.Step).Any(g => g.Count() > 1))
                    warnings.Add($"The source contains chords but '{target.Name}' is monophonic: only one note per step was kept");
                target.Notes.RemoveAll(n => n.Step >= dest && n.Step < dest + span * repeat);
                for (int r = 0; r < repeat; r++)
                    foreach (var (step, length, pitch, volume, instrument, velocity, notePan) in source)
                    {
                        int p = Math.Clamp(pitch + tr, 0, 127);
                        CheckRange(dst, p, warnings);
                        target.Place(new Note
                        {
                            // (the guard above keeps every copy's start below MaxSteps; a note must not reach past it either)
                            Step = dest + r * span + (step - from), Length = Math.Clamp(length, 1, SongValidator.MaxSteps - (dest + r * span + (step - from))), Pitch = p,
                            Volume = Math.Clamp(vol ?? volume, 0, 15), Instrument = instrument, Velocity = velocity, Pan = notePan,
                        }, poly);
                    }
                if (ExtendIfNeeded(dest + span * repeat) is { } w) warnings.Add(w);
                CheckPolyphony(dst, warnings);
                _w.SongEdited();
                return new { copied = source.Count * repeat, toChannel = target.Name, warnings };
            });

        Add("list_instruments",
            "List the song's instruments with all their parameters. 'for' is the channel kind an instrument was designed for ('synth' instruments of the studio console work on every track); " +
            "'defaultNote' is the pitch to place a drum sound at (on the studio console every drum has its own pitch so a whole kit can share one track). " +
            "Each entry also has 'family': chip (classic waveforms / 4-op FM / samples), dx (6-operator DX7-style FM, has a 'dx' block), analog (uses filter / unison / supersaw / sub oscillator or a multi-oscillator 'analog' block) drums (has a defaultNote or a drum-machine 'drum' block) or sample (an embedded user sample from import_sample / import_soundfont; its audio is shown as \"<N bytes>\"). " +
            "The studio console has 177 instruments (ids 60-83 'DX ...' presets, 84-103 analog presets, 104-116 multi-oscillator analog presets, 117-130 '808 ...' and 131-141 '909 ...' drum-machine kits, 142-177 'GM ...' General MIDI percussion: congas, bongos, timbales, agogo, tambourine, triangle, guiro, cuica, whistles, extra cymbals ...) and the full list is long: use brief:true for just id / name / for / family, " +
            "and family or id to get the full parameters of a few.",
            Schema("\"brief\":{\"type\":\"boolean\",\"description\":\"Only id, name, for, family, defaultNote (default false = all parameters)\"}," +
                   "\"family\":{\"type\":\"string\",\"enum\":[\"chip\",\"dx\",\"analog\",\"drums\",\"sample\"],\"description\":\"Only instruments of this family\"}," +
                   "\"id\":{\"type\":[\"integer\",\"string\"],\"description\":\"Only this instrument (id or name)\"}"),
            ListInstruments);

        Add("upsert_instrument",
            "Create a new instrument (omit id) or update an existing one (give id; only supplied fields change). Fields: " +
            "name; for (channel kind hint); defaultNote (MIDI); attackMs, decayMs, sustain (0..1), releaseMs - volume envelope stepped at 60 Hz; " +
            "duty (pulse duty index) and dutySeq (duty per 60 Hz frame, last value held); arpeggio (semitone offsets cycled every frame, e.g. [0,0,4,4,7,7] for a major chord); " +
            "vibratoDepth (semitones), vibratoRate (Hz), vibratoDelayMs; slideSemisPerFrame (pitch sweep, negative for kicks); " +
            "wave (waveform / sample / mode name - see get_console_info tips), waveData (custom wavetable), noiseShort (metallic noise), noisePeriod (AY); " +
            "pulseWidth (percent), pwmDepth, pwmRate (SID, studio); fm {algorithm, feedback, operators:[{multiple, level, attackMs, decayMs, sustain, releaseMs, detuneCents} x4]} for FM channels and studio tracks; " +
            "on the Yamaha OPL consoles (smsfm, adlib, opl3) a patch has 2 operators (opl3 '4-Op' channels: 2 or 4), each operator also takes wave (smsfm 0..1, adlib 0..3, opl3 0..7), tremolo and vibrato (true / false), " +
            "and fm.noise true turns the last operator into noise (drums; on x68000 only channel FM 8) - get_console_info explains the algorithms of each chip. " +
            "SYNTH FIELDS (studio console only; ignored with a warning on the classic chips): " +
            "wave \"supersaw\" (7 detuned saws); " +
            "envelopeCurve \"linear\" (default) | \"exponential\" (any console: fast-rising attack, natural exponential decay / release reaching -60 dB at decayMs / releaseMs - plucks, pianos, pads); " +
            "filter {type: lowpass (12 dB) | lowpass24 | ladder (Moog-style 24 dB, drive saturates inside the resonance loop - fat basses and leads) | highpass | bandpass | notch,cutoffHz 16..19800 (default 2000), resonance 0..1 (0.2), envAmount -96..96 semitones the filter envelope moves the cutoff (0), " +
            "attackMs (0), decayMs (300), sustain 0..1 (0), releaseMs (200), keyTrack 0..1 (0), lfoRateHz 0..50 (0 = off), lfoDepth 0..48 semitones, drive 0..1, velocityAmount -96..96 semitones at velocity 127}; " +
            "distortion {type soft | hard | cubic | diode | asym | tube | fold | sinefold | shape (default soft), amount 0..1 (0.5; 0 = shaper off), mix 0..1 (1), crushBits 1..16 (0 = off; bit crusher), downsample 1..64 (1 = off; sample-rate reducer)} after the filter, before the volume envelope; " +
            "unison {voices 1..7, detuneCents 0..100 (12), spread 0..1 (0.5)}; subLevel 0..1 (square sub-oscillator one octave down); glideMs (portamento from the previous note of the track); " +
            "dx = Yamaha DX7 style 6-operator FM patch (an emulation in the style of the DX7, not sample-exact; takes precedence over fm / wave): {algorithm 1..32, feedback 0..7, oscKeySync, transpose 0..48 (24 = none), " +
            "pitchRates[4], pitchLevels[4] (50 = no change), lfoSpeed, lfoDelay, lfoPmd, lfoAmd 0..99, lfoSync, lfoWave 0..5, pitchModSens 0..7, " +
            "operators: exactly 6 = OP1..OP6, each {rates[4] R1..R4 0..99 (99 fastest, R4 = release), levels[4] L1..L4 0..99 (L3 = sustain, L4 normally 0), outputLevel 0..99 (carrier loudness / modulator depth), " +
            "mode 0 ratio | 1 fixed, coarse 0..31 (ratio; 0 = 0.5), fine 0..99, detune -7..7, velocitySens 0..7, rateScaling 0..7, ampModSens 0..3, breakPoint 0..99, leftDepth, rightDepth 0..99, leftCurve, rightCurve 0..3}} " +
            "(get_console_info studio lists which operators are carriers in each algorithm). " +
            "analog = multi-oscillator subtractive patch (takes precedence over wave / fm; uses this instrument's ADSR, filter, unison, glideMs, vibrato and pwmDepth / pwmRate): " +
            "{oscillators: 1..3 of {wave saw | pulse | triangle | sine, octave -4..4, semitones -24..24, cents -100..100, level 0..1 (1), pulseWidth 5..95 percent (50)}, " +
            "sync true = oscillator 2 is hard-synced to oscillator 1 (set osc 1 level 0, tune osc 2 up and sweep it with the pitch envelope for the classic sync lead), ringLevel 0..1 (osc 1 x osc 2), noiseLevel 0..1, " +
            "pitchEnvAmount -48..48 semitones, pitchEnvDecayMs 1..10000 (200), pitchEnvTarget all | osc2 | osc3, drift 0..1 (random detune per note)}; " +
            "drum = synthesised drum-machine hit (takes precedence over analog / wave / fm): {type kick | snare | clap | rim | hat | openhat | tom | cowbell | clave | crash | ride | shaker, or the hand-percussion types conga (also bongos) | timbale | tambourine | triangle | whistle | guiro | cuica | vibraslap (these ignore the style), style \"808\" | \"909\", " +
            "tune -24..24 semitones, decay 0..1 (0.5), tone 0..1 (0.5, dark..bright), snap 0..1 (0.5: kick / tom punch, snare noise, clap tightness, cymbal noise), drive 0..1, chokeGroup 0..16 (drums of one group on a track cut each other: closed hat chokes open hat)}. " +
            "sample = embedded user audio {name, rate, rootNote 0..127, fineTuneCents -1200..1200, loopStart (-1 = one-shot), loopEnd (0 = end), data}: create it with import_sample / import_soundfont, " +
            "then tune it here (e.g. {\"id\":178,\"sample\":{\"rootNote\":57,\"loopStart\":1200}}); 'data' is shown as \"<N bytes>\" and is kept when that placeholder (or no data) is sent; \"sample\":null removes it. " +
            "A drum hit is a one-shot: the note length is ignored, the note volume is the accent, and a note above / below the instrument's defaultNote re-tunes it (so an '808 Long Kick' copy plays bass lines). " +
            "MERGE RULES when updating: nested objects (filter, unison, dx, analog, drum, fm) are merged field by field, so {\"id\":90,\"filter\":{\"cutoffHz\":900}} changes only the cutoff; " +
            "a field set to null is removed / reset to its default (\"filter\":null removes the filter); arrays are replaced whole, except that dx operators and analog oscillators may be given as an object keyed by number " +
            "to edit single ones: {\"id\":60,\"dx\":{\"operators\":{\"2\":{\"outputLevel\":80}}}} or {\"id\":104,\"analog\":{\"oscillators\":{\"2\":{\"cents\":12}}}}. Out-of-range values are clamped and unknown field names reported in 'warnings'. " +
            "Example (new filtered pad): {\"instrument\":{\"name\":\"My Pad\",\"for\":\"synth\",\"wave\":\"saw\",\"attackMs\":300,\"releaseMs\":600,\"unison\":{\"voices\":5,\"detuneCents\":18},\"filter\":{\"cutoffHz\":1200,\"resonance\":0.3,\"envAmount\":24,\"decayMs\":800}}}. " +
            "Example (tuned 909 kick): {\"instrument\":{\"id\":131,\"drum\":{\"tune\":-2,\"decay\":0.7,\"drive\":0.3}}}. " +
            "Returns the whole instrument plus 'family' and 'warnings'.",
            Schema("\"instrument\":{\"type\":\"object\",\"description\":\"Instrument fields; include id to update (merge), omit id to create\"}", "instrument"),
            UpsertInstrument);

        Add("play",
            "Start playback in the studio so the user can hear the song (re-renders the current state). Returns immediately.",
            Schema("\"fromStep\":{\"type\":\"integer\",\"description\":\"Default 0\"},\"loop\":{\"type\":\"boolean\",\"description\":\"Default: the song's loop setting\"}"),
            a =>
            {
                if (Bool(a, "loop") is { } loop) Song.Loop = loop;
                _w.StartPlayback(Int(a, "fromStep") ?? 0);
                return FormattableString.Invariant($"Playing '{Song.Name}' ({Song.DurationSeconds:0.0} s{(Song.Loop ? ", looping" : "")}).");
            });

        Add("stop", "Stop playback.", Schema(""), _ => { _w.StopPlayback(); return "Stopped."; });

        Add("save_project",
            "Save the song as a ChipTune Studio project file (.chiptune.json; it also stores the Python script that generated the song, if any). Without a path, saves to the project's current file. " +
            "A relative path is saved in the workspace folder (Documents\\ChipTune Studio).",
            Schema("\"path\":{\"type\":\"string\",\"description\":\"Path ending in .chiptune.json (absolute, or relative to the workspace folder)\"}"),
            a =>
            {
                string path = Str(a, "path") ?? _w.ProjectPath ?? throw new ArgumentException("The project has no file yet - supply a path");
                path = StudioPaths.ResolveForWrite(path, ".chiptune.json");
                ProjectIO.Save(Song, path);
                _w.MarkSaved(path);
                return "Saved " + path;
            });

        Add("load_project",
            "Open a ChipTune Studio project file (.chiptune.json), replacing the current song. A relative path is looked up in the workspace folder. " +
            "Every field is kept (instruments with filter / unison / dx, effects, sends, ducking, EQ, automation, note velocity / pan); out-of-range values are clamped and reported in 'warnings', " +
            "together with notes about features the song's console ignores.",
            Schema("\"path\":{\"type\":\"string\"}", "path"),
            a =>
            {
                string path = StudioPaths.Resolve(Str(a, "path") ?? "", ".chiptune.json");
                if (!File.Exists(path)) throw new FileNotFoundException("Project file not found: " + path);
                var warnings = new List<string>();
                Song raw;
                try { raw = ProjectIO.Load(path); }
                catch (JsonException ex) { throw new InvalidDataException("Not a valid project file: " + ex.Message); }
                var s = SongValidator.Repair(raw, warnings);
                _w.LoadSong(s, path);
                return warnings.Count == 0 ? SongView() : new { song = SongView(), warnings };
            });

        Add("load_example",
            "Open a built-in example track, replacing the current song: one per console template (including a polyphonic one for 'studio'), plus \"studio-synth\", " +
            "the showcase of the studio console's synth features (DX FM and filtered analog instruments, sidechain ducking, automation, reverb / delay / chorus sends, compressor and limiter). " +
            "Useful as a reference for how to arrange for that chip - read it with get_song, get_effects, get_automation and list_instruments.",
            Schema("\"console\":{\"type\":\"string\",\"description\":\"Console id from list_consoles, or \\\"studio-synth\\\" for the synth showcase (default: current song's console)\"}," +
                   "\"example\":{\"type\":\"string\",\"description\":\"Alias of console\"}"),
            a =>
            {
                string id = Str(a, "example") ?? Str(a, "console") ?? Con.Id;
                var song = ExampleSongs.Create(id.Trim()) ?? throw new ArgumentException($"Unknown example '{id}'. Examples: {string.Join(", ", ExampleSongs.Ids)}");
                _w.LoadSong(song, null);
                return SongView();
            });

        // ---------------------------------------------------------------- audio export

        AddBackground("export_audio",
            "Render the current song through the emulated sound chip and write an audio file: 44.1 kHz 16-bit stereo WAV, or MP3 (encoded with the Windows built-in encoder). " +
            "The format comes from the file extension unless 'format' is given. A relative path is written to the workspace folder (Documents\\ChipTune Studio); missing folders are created. " +
            "Returns the full path, duration, file size and 'analysis', a short mix summary of the exported audio: peakDb, lufs (integrated loudness; masters usually sit at -14..-9), crestDb, clippedSamples, " +
            "limiterMode (\"tanh\" soft clipper or \"lookahead\" = song.fx.limiter), limiterDrive, limiterOverdriven (true = the soft clipper is audibly squashing the mix: lower volumes or enable the limiter) and warnings. " +
            "Call analyze_mix for the full picture (spectrum, per-track levels, hints). A path ending in .mid writes a Standard MIDI File of the notes instead (same as export_midi; no audio is rendered).",
            Schema("\"path\":{\"type\":\"string\",\"description\":\"Output path ending in .wav or .mp3 (absolute, or relative to the workspace folder)\"}," +
                   "\"format\":{\"type\":\"string\",\"enum\":[\"wav\",\"mp3\",\"mid\"],\"description\":\"Default: from the file extension\"}," + ExportProps, "path"),
            a => ExportAudio(a, Str(a, "format")));

        AddBackground("export_wav",
            "Render the current song to a 44.1 kHz 16-bit stereo WAV file (same as export_audio with format wav).",
            Schema("\"path\":{\"type\":\"string\",\"description\":\"Output path ending in .wav (absolute, or relative to the workspace folder)\"}," + ExportProps, "path"),
            a => ExportAudio(a, "wav"));

        AddBackground("export_mp3",
            "Render the current song to an MP3 file (same as export_audio with format mp3). Needs the MP3 encoder that ships with Windows - python_status tells whether it is available.",
            Schema("\"path\":{\"type\":\"string\",\"description\":\"Output path ending in .mp3 (absolute, or relative to the workspace folder)\"}," + ExportProps, "path"),
            a => ExportAudio(a, "mp3"));

        // ---------------------------------------------------------------- python scripting

        AddBackground("run_python",
            "Compose (or transform) a whole song in Python code and load it into the studio - the best way to write complete, structured or polyphonic tracks. " +
            "CALL get_python_api FIRST: it documents the bundled 'chiptune' package (songs, tracks, patterns, chords, drums, instruments, export). " +
            "Workflow: write a script that imports chiptune, builds a Song for a console (use 'studio' for polyphonic music), and ends with song.load() and optionally song.export('name.mp3') / song.save(...) / play; " +
            "pass it as 'code' (or 'path' of a .py file). The studio runs it with its own bundled Python 3.13 (standard library only, no pip packages), then loads the song, " +
            "renders the requested WAV/MP3 exports and returns stdout, stderr and what was loaded/exported. " +
            "If ok is false read stderr (a Python traceback with script.py line numbers), fix the script and run it again. " +
            "The script's source is stored with the song (get_script) and shown in the studio's SCRIPT view. The song currently open is available to the script, so it can also edit it. " +
            "On the 'studio' console the package also covers the synth engine: instrument filters / unison / DX7-style 6-operator FM / multi-oscillator analog patches / 808 and 909 style drum machines (song.kit.use(\"909\")), song effects (reverb, delay, chorus, compressor, limiter), " +
            "channel sends / sidechain ducking / EQ, automation lanes and note velocity (get_python_api sections 19-28; song.sample(name, wav_path, root=...) embeds your own WAV; note that in Python the effects are song.effects - song.fx is the FX track). " +
            "When a song was loaded the result has 'analysis', a short mix summary (peakDb, lufs, clippedSamples, limiterMode, limiterOverdriven, warnings) - if limiterOverdriven is true or samples clip, " +
            "lower volumes or enable the limiter; each export has its own 'analysis' too. A script that calls song.analyze() (= \"analyze\": true in its result) gets the FULL analysis there instead: " +
            "the same fields plus stereoWidth, spectrum[{name, db, percent}], channels[{name, notes, peak, rms, peakDb, rmsDb}] and plain-language 'hints' (what analyze_mix reports). " +
            "Relative paths in the script resolve against the workspace folder (Documents\\ChipTune Studio).",
            Schema("\"code\":{\"type\":\"string\",\"description\":\"Python source to run\"}," +
                   "\"path\":{\"type\":\"string\",\"description\":\"Alternative to code: a .py file to run (absolute, or relative to the workspace folder)\"}," +
                   "\"timeoutSeconds\":{\"type\":\"number\",\"description\":\"Kill the script after this long (default 60, max 600). It covers the Python script only: the exports it asked for are rendered afterwards " +
                   "(reported as applySeconds; one run may export at most 120 minutes of audio in total)\"}," +
                   "\"load\":{\"type\":\"boolean\",\"description\":\"Load the song the script produced into the studio (default true). False = only run exports/saves.\"}," +
                   "\"args\":{\"type\":\"array\",\"items\":{\"type\":\"string\"},\"description\":\"Extra command line arguments (sys.argv[1:])\"}"),
            RunPython);

        AddBackground("get_python_api",
            "The reference for the Python 'chiptune' composing package used by run_python (API.md), preceded by a short status header (Python version, workspace folder, MP3 availability). " +
            "Read it before writing a script. With 'topic', only the matching '## ' section is returned (case-insensitive substring of the heading); an unknown topic lists the headings " +
            "(for the synth features of the studio console try analog, dx, effects, sidechain, automation, mixing, synthwave).",
            Schema("\"topic\":{\"type\":\"string\",\"description\":\"Optional section heading to return, e.g. song, tracks, notes, chords, drums, instruments, bridge, analog, dx, effects, sidechain, automation, mixing\"}"),
            a => PythonApi(Str(a, "topic")));

        Add("get_script",
            "The Python script that generated the current song (stored in the project file and shown in the studio's SCRIPT view), so it can be edited and re-run with run_python. " +
            "hasScript is false for songs made by hand or with the direct tools.",
            Schema(""),
            _ => string.IsNullOrWhiteSpace(Song.Script)
                ? new { song = Song.Name, hasScript = false, script = (string?)null, note = (string?)"This song has no Python script: it was made with the editor or the direct tools." }
                : new { song = Song.Name, hasScript = true, script = (string?)Song.Script, note = (string?)null });

        Add("show_view",
            "Switch what the studio window shows so the user sees the right thing: \"script\" (the Python editor with the script and its output), \"piano_roll\" (the note editor) or \"drum_grid\" (the step sequencer of the selected channel) in the centre panel; " +
            "\"fx\" opens the FX panel (song effects with on/off boxes and gauges), \"mix\" runs the mix analysis and opens the MIX panel (loudness, peak, clipping, spectrum, track levels, hints), " +
            "\"mixer\" opens the mixer (volume, pan, mute, solo, sends, level meters), \"none\" closes such a panel.",
            Schema("\"view\":{\"type\":\"string\",\"enum\":[\"script\",\"piano_roll\",\"drum_grid\",\"fx\",\"mix\",\"mixer\",\"none\"]}", "view"),
            a =>
            {
                string view = (Str(a, "view") ?? "").Trim().ToLowerInvariant().Replace(' ', '_');
                switch (view)
                {
                    case "script": case "piano_roll": case "drum_grid":
                        if (view != "script") _w.SetNoteView(view == "drum_grid" ? "drums" : "roll");
                        _w.ShowView(view == "script");
                        return "Showing the " + (view == "script" ? "SCRIPT" : view == "drum_grid" ? "DRUM GRID" : "PIANO ROLL") + " view.";
                    case "mixer": _w.ShowMixer(); return "Showing the mixer.";
                    case "fx": _w.ShowFxPanel(); return "Showing the FX panel.";
                    case "mix": _w.ShowMixPanel(); return "Analysing the mix; the MIX panel opens when the render is done.";
                    case "none": _w.CloseOverlay(); return "Panel closed.";
                    default: throw new ArgumentException("view must be \"script\", \"piano_roll\", \"drum_grid\", \"fx\", \"mix\", \"mixer\" or \"none\"");
                }
            });

        RegisterSynth();
        RegisterSamples();
        RegisterMidi();
        RegisterGameMusic();
        RegisterMml();
        RegisterTracks();

        AddBackground("python_status",
            "Status of the scripting and export features: bundled Python interpreter path and version, the chiptune library folder, the workspace folder that relative paths resolve against, " +
            "whether the chiptune package and its API reference are installed, and whether MP3 encoding is available on this PC.",
            Schema(""),
            _ => PythonStatus());
    }

    // ------------------------------------------------------------------ export

    object ExportAudio(JsonObject a, string? format)
    {
        var (path, fmt) = AudioExport.Target(Str(a, "path"), format);
        // snapshot on the UI thread, render + encode on this (request) thread so the window stays responsive
        var (song, con) = Ui(() => (ProjectIO.Clone(Song), Con));
        var info = AudioExport.Export(song, con, path, fmt, Int(a, "bitrateKbps") ?? 192, Int(a, "loops") ?? 1, Num(a, "tailSeconds") ?? 1.5);
        _w.Dispatcher.BeginInvoke(() => _w.ShowStatus($"EXPORTED {Path.GetFileName(info.Path)} · {info.Seconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} S"));
        if (info.Midi != null)
            return new JsonObject
            {
                ["exported"] = info.Path, ["format"] = "mid", ["seconds"] = info.Seconds, ["bytes"] = info.Bytes, ["tracks"] = info.Midi.Tracks, ["notes"] = info.Midi.Notes,
                ["drumNotes"] = info.Midi.DrumNotes, ["trackSummary"] = new JsonArray(info.Midi.TrackSummary.Select(t => (JsonNode?)t).ToArray()),
                ["note"] = "A MIDI file holds the notes only: instrument sounds, effects and automation are not in it (General MIDI programs are guessed from the instrument names).",
            };
        return new JsonObject
        {
            ["exported"] = info.Path, ["format"] = info.Format, ["seconds"] = info.Seconds, ["bytes"] = info.Bytes,
            ["analysis"] = info.Analysis?.DeepClone(),
        };
    }

    // ------------------------------------------------------------------ python

    const int MaxOutputChars = 12_000;

    static string Trim(string text)
    {
        if (text.Length <= MaxOutputChars) return text;
        int head = MaxOutputChars * 2 / 3, tail = MaxOutputChars - head;
        return text[..head] + $"\n[... {text.Length - MaxOutputChars} characters omitted ...]\n" + text[^tail..];
    }

    object RunPython(JsonObject a)
    {
        string? code = Str(a, "code"), path = Str(a, "path");
        if (string.IsNullOrWhiteSpace(code) && string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Give the Python source in 'code' (or the 'path' of a .py file). Call get_python_api for the chiptune package reference.");
        var args = (a["args"] as JsonArray)?.Select(n => n is JsonValue v && v.TryGetValue(out string? s) ? s : n?.ToJsonString() ?? "").ToList();

        var o = _w.Scripts.RunAsync(new ScriptRunOptions
        {
            Code = string.IsNullOrWhiteSpace(code) ? null : code,
            Path = path,
            TimeoutSeconds = (int)Math.Ceiling(Math.Clamp(Num(a, "timeoutSeconds") ?? 60, 1, ScriptService.MaxTimeoutSeconds)),
            Load = Bool(a, "load") ?? true,
            Args = args,
            Origin = "CLAUDE (MCP)",
            Analyze = true,
        }).GetAwaiter().GetResult();

        object? loaded = o.SongLoaded ? Ui(SongView) : null;
        string stderr = o.Stderr;
        if (o.Error != null) stderr = (stderr.Length > 0 ? stderr.TrimEnd() + "\n" : "") + "[studio] " + o.Error;
        // a dictionary keeps explicit nulls (loadedSong: null) in the JSON
        var result = new Dictionary<string, object?>
        {
            ["ok"] = o.Ok,
            ["exitCode"] = o.ExitCode,
            ["timedOut"] = o.TimedOut,
            ["seconds"] = o.Seconds,
            ["applySeconds"] = o.ApplySeconds,
            ["cancelled"] = o.Cancelled,
            ["stdout"] = Trim(o.Stdout),
            ["stderr"] = Trim(stderr),
            ["warnings"] = o.Warnings,
            ["loadedSong"] = loaded,
            ["playing"] = o.Playing,
            ["analysis"] = o.Analysis,
            ["exported"] = o.Exported.Select(e => e.ToJson()),
            ["saved"] = o.Saved,
            ["sessionDir"] = o.SessionDir,
        };
        return result;
    }

    object PythonStatus()
    {
        var host = _w.Scripts.Host;
        bool mp3 = Mp3Encoder.IsAvailable(out string? mp3Reason);
        string? api = _w.Scripts.ApiDocPath;
        return new Dictionary<string, object?>
        {
            ["pythonAvailable"] = host != null,
            ["pythonVersion"] = host?.Version,
            ["pythonPath"] = host?.PythonExe,
            ["pythonSource"] = host?.Source,
            ["problem"] = _w.Scripts.HostProblem,
            ["libraryDir"] = host?.LibraryDir,
            ["chiptunePackageInstalled"] = _w.Scripts.HasPackage,
            ["apiReference"] = api != null && File.Exists(api) ? api : null,
            ["workspaceDir"] = StudioPaths.Workspace,
            ["sessionsDir"] = host?.SessionsRoot,
            ["scriptRunning"] = _w.Scripts.IsRunning,
            ["mp3Available"] = mp3,
            ["mp3Problem"] = mp3Reason,
            ["maxTimeoutSeconds"] = ScriptService.MaxTimeoutSeconds,
        };
    }

    string PythonApi(string? topic)
    {
        var host = _w.Scripts.Host;
        bool mp3 = Mp3Encoder.IsAvailable(out _);
        string header = host == null
            ? $"[studio] Python is NOT available: {_w.Scripts.HostProblem}\n"
            : $"[studio] Python {host.Version} ({host.Source}) · workspace: {StudioPaths.Workspace} · MP3 export: {(mp3 ? "available" : "NOT available (use WAV)")}\n";
        string? path = _w.Scripts.ApiDocPath;
        if (path == null || !File.Exists(path))
            return header + "\n[studio] The API reference (python\\chiptune\\API.md) is MISSING from this installation" +
                   (path != null ? $" (expected at {path})" : "") + ".\n" +
                   "run_python still works with the raw session protocol: the script reads os.environ['CHIPTUNE_SESSION_DIR'] + '/catalog.json' (all consoles, channels and default instruments) " +
                   "and '/input_song.json' (the open song), and writes '/result.json' = {\"version\":1,\"song\":<project JSON>|null,\"exports\":[{\"path\",\"format\":\"wav\"|\"mp3\",\"song\":null,\"bitrateKbps\":192,\"loops\":1,\"tailSeconds\":1.5}]," +
                   "\"saves\":[{\"path\",\"song\":null}],\"play\":false,\"analyze\":false,\"warnings\":[]} (\"analyze\": true adds the full mix analysis to the run_python result). " +
                   "Project JSON = {name, consoleId, bpm, stepsPerBeat, lengthSteps, loop, echoEnabled, " +
                   "channels:[{name, instrument:id, volume:0..1, pan:-1..1, muted, reverbSend?, delaySend?, chorusSend?, duck?, eq?, automation?:[{param, curve, points:[{step, value}]}], " +
                   "notes:[{step, length, pitch:midi, volume:0..15, instrument?:id, velocity?:0..127, pan?:-1..1}]}], instruments:[{id, name, for, ..., filter?, unison?, subLevel?, glideMs?, dx?}], fx?:{reverb, delay, chorus, compressor, limiter}, automation?} " +
                   "with exactly the console's channels in order; catalog.json \"features\" documents the synth fields.";
        string doc = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(topic)) return header + "\n" + doc;

        // split into "## " sections
        var lines = doc.Replace("\r\n", "\n").Split('\n');
        var sections = new List<(string heading, int start)>();
        bool fence = false;
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].TrimStart().StartsWith("```")) fence = !fence;
            if (!fence && lines[i].StartsWith("## ")) sections.Add((lines[i][3..].Trim(), i));
        }
        string want = topic.Trim();
        var hits = sections.Where(s => s.heading.Contains(want, StringComparison.OrdinalIgnoreCase)).ToList();
        // "songs" -> the "Song" heading
        if (hits.Count == 0 && want.Length > 3 && want.EndsWith("s", StringComparison.OrdinalIgnoreCase))
            hits = sections.Where(s => s.heading.Contains(want[..^1], StringComparison.OrdinalIgnoreCase)).ToList();
        if (hits.Count == 0)
        {
            // fall back to the sections whose body mentions the topic most often (e.g. "export" -> the studio bridge section)
            int Mentions(int i)
            {
                int end = i + 1 < sections.Count ? sections[i + 1].start : lines.Length, n = 0;
                for (int l = sections[i].start; l < end; l++)
                    for (int at = lines[l].IndexOf(want, StringComparison.OrdinalIgnoreCase); at >= 0; at = lines[l].IndexOf(want, at + want.Length, StringComparison.OrdinalIgnoreCase)) n++;
                return n;
            }
            hits = sections.Select((s, i) => (s, n: Mentions(i))).Where(x => x.n > 0)
                .OrderByDescending(x => x.n).ThenBy(x => x.s.start).Take(3).Select(x => x.s).ToList();
            if (hits.Count == 0)
                return header + $"\nNo section matches '{topic}'. Sections of the API reference:\n" + string.Join("\n", sections.Select(s => "- " + s.heading)) +
                       "\n\nCall get_python_api without a topic for the whole document.";
            header += $"[studio] No heading matches '{topic}'; showing the sections that mention it.\n";
        }
        var sb = new System.Text.StringBuilder(header).Append('\n');
        foreach (var (heading, start) in hits)
        {
            int idx = sections.FindIndex(s => s.start == start);
            int end = idx + 1 < sections.Count ? sections[idx + 1].start : lines.Length;
            sb.Append(string.Join("\n", lines.Skip(start).Take(end - start)).TrimEnd()).Append("\n\n");
        }
        sb.Append("[studio] Other sections: ").Append(string.Join(" | ", sections.Where(s => hits.All(h => h.start != s.start)).Select(s => s.heading)));
        return sb.ToString();
    }

    // ------------------------------------------------------------------ write_sequence

    /// <summary>Split on white space, keeping a bracketed chord "[C4 E4 G4]:4" together as one token.</summary>
    static List<string> Tokenize(string seq)
    {
        var tokens = new List<string>();
        int i = 0, n = seq.Length;
        while (i < n)
        {
            if (char.IsWhiteSpace(seq[i])) { i++; continue; }
            int start = i;
            if (seq[i] == '[')
            {
                int close = seq.IndexOf(']', i);
                if (close < 0) throw new ArgumentException($"Chord '{seq[i..Math.Min(n, i + 20)]}...' is missing its closing ']'");
                i = close + 1;
            }
            while (i < n && !char.IsWhiteSpace(seq[i])) i++;
            tokens.Add(seq[start..i]);
        }
        return tokens;
    }

    object WriteSequence(JsonObject a)
    {
        int ci = ChannelIndex(a);
        var ch = Song.Channels[ci];
        int poly = Poly(ci);
        int start = Math.Max(0, Int(a, "startStep") ?? 0);
        int repeat = Math.Clamp(Int(a, "repeat") ?? 1, 1, 256);
        int defVol = Math.Clamp(Int(a, "volume") ?? 15, 0, 15);
        int transpose = Int(a, "transpose") ?? 0;
        int? defInst = InstrumentId(a["instrument"]);
        int? defVel = Int(a, "velocity") is { } dv ? Math.Clamp(dv, 0, 127) : null;
        double? defPan = Num(a, "pan") is { } dp ? Math.Clamp(dp, -1, 1) : null;
        string seq = Str(a, "sequence") ?? throw new ArgumentException("'sequence' is required");

        // parse once
        var parsed = new List<(int offset, int len, int pitch, int vol, int? inst, int? vel, double? pan)>();
        int pos = 0;
        foreach (string token in Tokenize(seq))
        {
            if (token == "|") continue;
            string head, rest;
            bool bracket = token[0] == '[';
            if (bracket)
            {
                int close = token.IndexOf(']');
                head = token[1..close];
                rest = token[(close + 1)..];
                if (rest.Length > 0 && rest[0] != ':') throw new ArgumentException($"Token '{token}': expected ':' after the chord, e.g. [C4 E4 G4]:4");
            }
            else
            {
                int colon = token.IndexOf(':');
                head = colon < 0 ? token : token[..colon];
                rest = colon < 0 ? "" : token[colon..];
            }

            int len = 1, vol = defVol;
            int? inst = defInst, vel = defVel;
            double? pan = defPan;
            foreach (string part in rest.Split(':', StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(part, out int l))
                {
                    if (l > SongValidator.MaxSteps) throw new ArgumentException($"Token '{token}': length {l} is more than {SongValidator.MaxSteps} steps, the longest a song can be");
                    len = Math.Max(1, l);
                }
                else if (part.StartsWith("vel", StringComparison.OrdinalIgnoreCase) && int.TryParse(part.AsSpan(3), out int ve)) vel = Math.Clamp(ve, 0, 127);
                else if (part.StartsWith("pan", StringComparison.OrdinalIgnoreCase) && double.TryParse(part.AsSpan(3), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double pn) && double.IsFinite(pn)) pan = Math.Clamp(pn, -1, 1);
                else if ((part[0] is 'v' or 'V') && int.TryParse(part.AsSpan(1), out int v)) vol = Math.Clamp(v, 0, 15);
                else if ((part[0] is 'i' or 'I') && int.TryParse(part.AsSpan(1), out int id))
                    inst = Song.FindInstrument(id)?.Id ?? throw new ArgumentException($"Token '{token}': no instrument with id {id}");
                else throw new ArgumentException($"Token '{token}': cannot parse '{part}' (expected a length, vN = volume 0..15, iN = instrument id, velN = velocity 0..127 or panX = pan -1..1)");
            }

            // (every token is at most MaxSteps long and this stops right after the limit is passed, so pos cannot overflow)
            if ((long)pos + len > SongValidator.MaxSteps)
                throw new ArgumentException($"The sequence is longer than {SongValidator.MaxSteps} steps, the longest a song can be (at token '{token}')");
            if (!bracket && head is "R" or "r" or "-" or "." or "_") { pos += len; continue; }

            string[] names = bracket || head.Contains('+')
                ? head.Split(new[] { ' ', '\t', '\r', '\n', ',', '+' }, StringSplitOptions.RemoveEmptyEntries)
                : new[] { head };
            if (names.Length == 0) throw new ArgumentException($"Token '{token}': the chord is empty");
            if (names.Length > 1 && poly <= 1)
                throw new ArgumentException(
                    $"Token '{token}' is a chord, but channel '{ch.Name}' on {Con.Name} is monophonic (polyphony 1): it can only play one note at a time. " +
                    "Fake the chord with an arpeggio instrument (upsert_instrument with arpeggio, e.g. [0,0,4,4,7,7] for a major triad, then write just the root note), " +
                    "spread the chord notes over several channels, or compose on the polyphonic 'studio' console (new_song console=studio).");
            var pitches = new List<int>();
            foreach (string nm in names)
            {
                if (!Music.TryParseNote(nm, out int pitch))
                    throw new ArgumentException($"Token '{token}': '{nm}' is not a note (use e.g. C4, F#3, Bb5, R for a rest, or [C4 E4 G4] for a chord on a polyphonic channel)");
                pitch = Math.Clamp(pitch + transpose, 0, 127);
                if (!pitches.Contains(pitch)) pitches.Add(pitch);
            }
            foreach (int pitch in pitches) parsed.Add((pos, len, pitch, vol, inst, vel, pan));
            pos += len;
        }
        if (pos == 0) throw new ArgumentException("The sequence is empty");
        if ((long)start + (long)pos * repeat > SongValidator.MaxSteps)
            throw new ArgumentException($"The sequence would end at step {(long)start + (long)pos * repeat}; songs are limited to {SongValidator.MaxSteps} steps");

        int end = start + pos * repeat;
        if (Bool(a, "clearRange") != false) ch.Notes.RemoveAll(n => n.Step >= start && n.Step < end);
        var warnings = new HashSet<string>();
        for (int r = 0; r < repeat; r++)
            foreach (var (offset, len, pitch, vol, inst, vel, pan) in parsed)
            {
                CheckRange(ci, pitch, warnings);
                ch.Place(new Note { Step = start + r * pos + offset, Length = len, Pitch = pitch, Volume = vol, Instrument = inst, Velocity = vel, Pan = pan }, poly);
            }
        if (ExtendIfNeeded(end) is { } w) warnings.Add(w);
        CheckPolyphony(ci, warnings);
        if (!Con.SupportsSynthFeatures && parsed.Any(p => p.vel != null || p.pan != null))
            warnings.Add($"note velocity / pan are ignored on console '{Con.Id}' (studio console only)");
        _w.SongEdited();
        return new { channel = ch.Name, polyphony = poly, notesWritten = parsed.Count * repeat, startStep = start, endStep = end, sequenceLengthSteps = pos, warnings };
    }
}
