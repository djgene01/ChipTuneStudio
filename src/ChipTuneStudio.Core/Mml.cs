using System.Globalization;
using System.Text;

namespace ChipTuneStudio.Core;

/// <summary>Options for parsing MML text into a Song.</summary>
public sealed class MmlImportOptions
{
    public string? ConsoleId { get; set; }
    public string? Name { get; set; }
    public double? Bpm { get; set; }
    public int? StepsPerBeat { get; set; }
}

public sealed class MmlReport
{
    public string Console { get; set; } = "";
    public double Bpm { get; set; }
    public int StepsPerBeat { get; set; }
    public int LengthSteps { get; set; }
    public int NotesImported { get; set; }
    public int ChannelsUsed { get; set; }
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Two-way Music Macro Language (MML) parser and exporter designed for both AI agents and human chiptune artists.
/// Supports classic chiptune MML (ppmck / MCK / Mabinogi style) plus polyphonic chords and named instruments:
///   Headers: #title, #console, #bpm, #stepsPerBeat, #loop, #echo, #octave-rev
///   Channels: A..Z at line start, "ch0:" / "[Track 1]" headers, or comma-separated tracks ("MML@ ..., ...;")
///   Commands: notes c..b (+/#/-), lengths (1..64, dotted ., exact =steps), ties (&amp; or ^), rests r, MIDI note n60,
///             chords (c e g)4, tempo t150, octave o4 / &gt; / &lt;, default length l8, volume v0..15, gate q1..8,
///             instrument @1 or @"FM Synth", channel @vol(0.8) / @pan(-0.5), loops [ ... | ... ]n, comments ; or //.
/// </summary>
public static class Mml
{
    const int MaxExpandedChars = 256 * 1024;
    const int MaxNotesPerChannel = 65536;
    const int MaxLoopDepth = 8;

    static readonly string[] SharpNames = { "c", "c+", "d", "d+", "e", "f", "f+", "g", "g+", "a", "a+", "b" };

    static int LetterPitchClass(char c) => char.ToLowerInvariant(c) switch
    {
        'c' => 0, 'd' => 2, 'e' => 4, 'f' => 5, 'g' => 7, 'a' => 9, 'b' => 11, _ => -1,
    };

    // ------------------------------------------------------------------ Parse full song

    public static Song Parse(string text, MmlImportOptions? options, out MmlReport report)
    {
        report = new MmlReport();
        if (string.IsNullOrWhiteSpace(text))
            throw new FormatException("MML text is empty");

        // Extract header directives and split into per-channel MML bodies
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var tracks = SplitTracks(text, headers, report.Warnings);

        string consoleId = options?.ConsoleId
            ?? (headers.TryGetValue("console", out var hc) ? hc.Trim() : null)
            ?? "nes";
        var con = Consoles.Find(consoleId)
            ?? throw new ArgumentException($"Unknown console '{consoleId}'. Valid ids: {string.Join(", ", Consoles.All.Select(c => c.Id))}");

        string name = options?.Name
            ?? (headers.TryGetValue("title", out var ht) && !string.IsNullOrWhiteSpace(ht) ? ht.Trim() : null)
            ?? $"MML {con.Name} Song";

        var song = con.CreateSong(name);
        song.StepsPerBeat = options?.StepsPerBeat
            ?? (headers.TryGetValue("stepsPerBeat", out var hs) && int.TryParse(hs, out int spb) ? Math.Clamp(spb, 1, 48) : 4);
        if (options?.Bpm is { } optBpm) song.Bpm = Math.Clamp(optBpm, 20, 400);
        else if (headers.TryGetValue("bpm", out var hb) && double.TryParse(hb, NumberStyles.Float, CultureInfo.InvariantCulture, out double hbpm))
            song.Bpm = Math.Clamp(hbpm, 20, 400);
        if (headers.TryGetValue("loop", out var hl)) song.Loop = !hl.Equals("false", StringComparison.OrdinalIgnoreCase) && hl != "0";
        if (headers.TryGetValue("echo", out var he)) song.EchoEnabled = he.Equals("true", StringComparison.OrdinalIgnoreCase) || he == "1";
        bool octaveRev = headers.ContainsKey("octave-rev") || headers.ContainsKey("octaverev");

        bool bpmLocked = options?.Bpm != null || headers.ContainsKey("bpm");
        int maxEnd = 0;

        foreach (var (chIndex, body) in tracks.OrderBy(kv => kv.Key))
        {
            if (chIndex < 0) continue;
            if (chIndex >= con.MaxChannels)
            {
                report.Warnings.Add($"channel {chIndex} exceeds {con.Id}'s {con.MaxChannels} channels and was skipped");
                continue;
            }
            while (song.Channels.Count <= chIndex)
            {
                if (con.FlexibleChannels) TrackOps.Add(song, con, $"Track {song.Channels.Count + 1}");
                else song.Channels.Add(new Channel { Name = con.Channels[song.Channels.Count].Name, Instrument = song.Instruments.FirstOrDefault()?.Id ?? 1 });
            }

            int end = ParseChannelInto(body, song, con, chIndex, 0, octaveRev, ref bpmLocked, report.Warnings, out int placed);
            if (placed > 0) report.ChannelsUsed++;
            report.NotesImported += placed;
            if (end > maxEnd) maxEnd = end;
        }

        int barSteps = Math.Max(1, song.StepsPerBeat) * 4;
        song.LengthSteps = Math.Max(barSteps, ((Math.Max(1, maxEnd) + barSteps - 1) / barSteps) * barSteps);

        report.Console = con.Id;
        report.Bpm = song.Bpm;
        report.StepsPerBeat = song.StepsPerBeat;
        report.LengthSteps = song.LengthSteps;
        return song;
    }

    /// <summary>Parse single-track MML directly onto one channel of an existing song.</summary>
    public static int ParseTrack(string mml, Song song, ConsoleTemplate con, int channelIndex, int startStep, bool clear, out MmlReport report)
    {
        report = new MmlReport { Console = con.Id, Bpm = song.Bpm, StepsPerBeat = song.StepsPerBeat };
        if (channelIndex < 0 || channelIndex >= song.Channels.Count)
            throw new ArgumentOutOfRangeException(nameof(channelIndex), $"Channel {channelIndex} does not exist (song has {song.Channels.Count} channels)");
        if (clear) song.Channels[channelIndex].Notes.Clear();

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Strip comments & optional header lines, keep body
        var sb = new StringBuilder();
        foreach (var raw in mml.Replace("\r\n", "\n").Split('\n'))
        {
            string line = StripComment(raw).Trim();
            if (line.Length == 0) continue;
            if (TryHeader(line, headers)) continue;
            sb.Append(line).Append(' ');
        }
        bool octaveRev = headers.ContainsKey("octave-rev") || headers.ContainsKey("octaverev");
        bool bpmLocked = true; // don't unexpectedly hijack an existing song's BPM unless #bpm is explicit
        if (headers.TryGetValue("bpm", out var hb) && double.TryParse(hb, NumberStyles.Float, CultureInfo.InvariantCulture, out double hbpm))
            song.Bpm = Math.Clamp(hbpm, 20, 400);

        int end = ParseChannelInto(sb.ToString(), song, con, channelIndex, Math.Max(0, startStep), octaveRev, ref bpmLocked, report.Warnings, out int placed);
        int barSteps = Math.Max(1, song.StepsPerBeat) * 4;
        if (end > song.LengthSteps)
            song.LengthSteps = ((end + barSteps - 1) / barSteps) * barSteps;

        report.Bpm = song.Bpm;
        report.LengthSteps = song.LengthSteps;
        report.NotesImported = placed;
        report.ChannelsUsed = placed > 0 ? 1 : 0;
        return placed;
    }

    // ------------------------------------------------------------------ Track splitting

    static string StripComment(string line)
    {
        bool inQuote = false;
        char q = '\0';
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inQuote) { if (c == q) inQuote = false; continue; }
            if (c is '"' or '\'') { inQuote = true; q = c; continue; }
            if (c == ';') return line[..i];
            if (c == '/' && i + 1 < line.Length && line[i + 1] == '/') return line[..i];
        }
        return line;
    }

    static bool TryHeader(string line, Dictionary<string, string> headers)
    {
        if (!line.StartsWith('#')) return false;
        int sp = line.IndexOfAny(new[] { ' ', '\t', ':' });
        if (sp < 0)
        {
            string key = line[1..].Trim();
            if (key.Length > 0) { headers[key] = "true"; return true; }
            return false;
        }
        string k = line[1..sp].Trim();
        string v = line[(sp + 1)..].Trim().TrimStart(':').Trim();
        if (k.Equals("track", StringComparison.OrdinalIgnoreCase) || k.Equals("ch", StringComparison.OrdinalIgnoreCase))
            return false; // track selector, not a song header
        headers[k] = v;
        return true;
    }

    static Dictionary<int, string> SplitTracks(string text, Dictionary<string, string> headers, List<string> warnings)
    {
        var map = new Dictionary<int, StringBuilder>();
        void Append(int ch, string s)
        {
            if (!map.TryGetValue(ch, out var sb)) map[ch] = sb = new StringBuilder();
            sb.Append(s).Append(' ');
        }

        // Handle Mabinogi-style "MML@ ..., ..., ...;"
        string trimmedAll = text.Trim();
        if (trimmedAll.StartsWith("MML@", StringComparison.OrdinalIgnoreCase))
        {
            string body = trimmedAll[4..].Trim().TrimEnd(';');
            var parts = SplitOutsideQuotes(body, ',');
            for (int i = 0; i < parts.Count; i++) Append(i, parts[i]);
            return map.ToDictionary(kv => kv.Key, kv => kv.Value.ToString());
        }

        var lines = text.Replace("\r\n", "\n").Split('\n');
        var active = new List<int>();
        bool anyExplicit = false;
        var unlabelled = new StringBuilder();

        foreach (var raw in lines)
        {
            string line = StripComment(raw).Trim();
            if (line.Length == 0) continue;
            if (TryHeader(line, headers)) continue;

            // Check explicit track header: "ch0: ...", "track 1: ...", "#track 2", "[Track 1]"
            if (TryTrackHeader(line, out var chs, out string rest))
            {
                anyExplicit = true;
                active = chs;
                if (rest.Length > 0) foreach (int c in active) Append(c, rest);
                continue;
            }

            // Classic ppmck line prefix: uppercase channel letter(s) followed by whitespace, e.g. "A o4 l8 c d e" or "AB t140"
            if (TryLetterPrefix(line, out var lchs, out string lrest))
            {
                anyExplicit = true;
                active = lchs;
                if (lrest.Length > 0) foreach (int c in active) Append(c, lrest);
                continue;
            }

            if (active.Count > 0)
            {
                foreach (int c in active) Append(c, line);
            }
            else
            {
                unlabelled.Append(line).Append(' ');
            }
        }

        if (!anyExplicit)
        {
            string all = unlabelled.ToString().Trim();
            if (all.Length > 0)
            {
                // Allow comma-separated channels when no explicit track prefixes are used
                var parts = SplitOutsideQuotes(all, ',');
                for (int i = 0; i < parts.Count; i++) Append(i, parts[i]);
            }
        }
        else if (unlabelled.Length > 0)
        {
            // Unlabelled MML before any track prefix goes to channel 0
            var existing = map.TryGetValue(0, out var sb0) ? sb0.ToString() : "";
            map[0] = new StringBuilder(unlabelled.ToString()).Append(' ').Append(existing);
        }

        return map.ToDictionary(kv => kv.Key, kv => kv.Value.ToString());
    }

    static bool TryTrackHeader(string line, out List<int> channels, out string rest)
    {
        channels = new(); rest = "";
        // "#track N" or "track N[: ...]" or "chN[: ...]"
        string s = line;
        if (s.StartsWith("#track", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        if (s.StartsWith("track", StringComparison.OrdinalIgnoreCase) && s.Length > 5 && (s[5] == ' ' || s[5] == '\t' || char.IsDigit(s[5])))
        {
            int i = 5;
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            int start = i;
            while (i < s.Length && char.IsDigit(s[i])) i++;
            if (i > start && int.TryParse(s[start..i], out int num))
            {
                channels.Add(num);
                rest = s[i..].TrimStart(':', ' ', '\t');
                return true;
            }
        }
        if (s.StartsWith("ch", StringComparison.OrdinalIgnoreCase) && s.Length > 2 && char.IsDigit(s[2]))
        {
            int i = 2;
            while (i < s.Length && char.IsDigit(s[i])) i++;
            if (i < s.Length && s[i] == ':' || i == s.Length || char.IsWhiteSpace(s[i]))
            {
                if (int.TryParse(s[2..i], out int num))
                {
                    channels.Add(num);
                    rest = s[i..].TrimStart(':', ' ', '\t');
                    return true;
                }
            }
        }
        return false;
    }

    static bool TryLetterPrefix(string line, out List<int> channels, out string rest)
    {
        channels = new(); rest = "";
        // One or more uppercase A..Z followed by space/tab or ':' (e.g. "A o4 c d e", "A: o4 c d e", "AB t140")
        // Avoid matching MML commands like "C4" or "A+" or "B-" (where next char is digit/+/#/-/.).
        int i = 0;
        while (i < line.Length && line[i] >= 'A' && line[i] <= 'Z') i++;
        if (i == 0 || i > 6 || i >= line.Length) return false;
        char sep = line[i];
        if (sep != ' ' && sep != '\t' && sep != ':') return false;
        // Single uppercase note letter followed by space could still be a note if it's inside an unlabelled uppercase MML string,
        // EXCEPT in MML notes are usually followed by more notes or digits; if it's followed by ':' it's definitely a track prefix,
        // or if it's A..Z followed by space and the rest contains MML commands (o/l/t/v/@/r/a-g) and isn't just single uppercase notes.
        if (sep == ':')
        {
            for (int k = 0; k < i; k++) channels.Add(line[k] - 'A');
            rest = line[(i + 1)..].Trim();
            return true;
        }
        // Check if it looks like classic ppmck "A o4 l8 c d e" (rest starts with lowercase or symbol, or channel letter is > G or multi-letter)
        string after = line[(i + 1)..].TrimStart();
        if (after.Length == 0) return false;
        bool definitelyTrack = i > 1 || line[0] > 'G' || char.IsLower(after[0]) || after[0] is '@' or '[' or '(' or '>' or '<' or '|';
        if (!definitelyTrack) return false;
        for (int k = 0; k < i; k++) channels.Add(line[k] - 'A');
        rest = after;
        return true;
    }

    static List<string> SplitOutsideQuotes(string s, char sep)
    {
        var list = new List<string>();
        var cur = new StringBuilder();
        bool inQ = false; char q = '\0';
        foreach (char c in s)
        {
            if (inQ) { cur.Append(c); if (c == q) inQ = false; continue; }
            if (c is '"' or '\'') { inQ = true; q = c; cur.Append(c); continue; }
            if (c == sep) { list.Add(cur.ToString()); cur.Clear(); continue; }
            cur.Append(c);
        }
        list.Add(cur.ToString());
        return list;
    }

    // ------------------------------------------------------------------ Loop expansion

    static string ExpandLoops(string src, List<string> warnings)
    {
        int i = 0;
        var sb = new StringBuilder(src.Length);
        ExpandBlock(src, ref i, 0, sb, warnings);
        return sb.ToString();
    }

    static void ExpandBlock(string src, ref int i, int depth, StringBuilder dst, List<string> warnings)
    {
        bool inQ = false; char q = '\0';
        while (i < src.Length)
        {
            if (dst.Length > MaxExpandedChars)
            {
                warnings.Add("MML loop expansion hit the size limit and was truncated");
                i = src.Length;
                return;
            }
            char c = src[i];
            if (inQ) { dst.Append(c); if (c == q) inQ = false; i++; continue; }
            if (c is '"' or '\'') { inQ = true; q = c; dst.Append(c); i++; continue; }
            if (c == '[')
            {
                if (depth >= MaxLoopDepth)
                {
                    warnings.Add($"MML loops nested deeper than {MaxLoopDepth} were flattened");
                    i++;
                    continue;
                }
                i++; // skip '['
                var beforeBreak = new StringBuilder();
                var afterBreak = new StringBuilder();
                bool seenBreak = false;
                int nested = 0;
                bool lq = false; char lqc = '\0';
                while (i < src.Length)
                {
                    char ch = src[i++];
                    if (lq) { (seenBreak ? afterBreak : beforeBreak).Append(ch); if (ch == lqc) lq = false; continue; }
                    if (ch is '"' or '\'') { lq = true; lqc = ch; (seenBreak ? afterBreak : beforeBreak).Append(ch); continue; }
                    if (ch == '[') { nested++; (seenBreak ? afterBreak : beforeBreak).Append(ch); continue; }
                    if (ch == ']')
                    {
                        if (nested == 0) break;
                        nested--;
                        (seenBreak ? afterBreak : beforeBreak).Append(ch);
                        continue;
                    }
                    if (ch == '|' && nested == 0 && !seenBreak) { seenBreak = true; continue; }
                    (seenBreak ? afterBreak : beforeBreak).Append(ch);
                }
                int count = 2;
                int numStart = i;
                while (i < src.Length && char.IsDigit(src[i])) i++;
                if (i > numStart && int.TryParse(src[numStart..i], out int parsed)) count = Math.Clamp(parsed, 0, 128);
                string head = beforeBreak.ToString(), tail = afterBreak.ToString();
                for (int rep = 0; rep < count; rep++)
                {
                    int p1 = 0;
                    ExpandBlock(head, ref p1, depth + 1, dst, warnings);
                    if (seenBreak && rep < count - 1)
                    {
                        int p2 = 0;
                        ExpandBlock(tail, ref p2, depth + 1, dst, warnings);
                    }
                }
                continue;
            }
            dst.Append(c);
            i++;
        }
    }

    // ------------------------------------------------------------------ Channel parser

    static int ParseChannelInto(string raw, Song song, ConsoleTemplate con, int chIndex, int startStep,
        bool octaveRev, ref bool bpmLocked, List<string> warnings, out int notesPlaced)
    {
        int placed = 0;
        string s = ExpandLoops(raw, warnings);
        var ch = song.Channels[chIndex];
        var spec = con.SpecOf(song, chIndex);
        double wholeSteps = Math.Max(1, song.StepsPerBeat) * 4.0;

        int octave = 4;
        double defaultLen = wholeSteps / 4.0; // l4
        int volume = 13;
        int gate = 8; // q8 = full length
        int? curInst = null;
        bool anyNoteYet = false;
        double cursor = startStep;
        int i = 0;

        double ReadDuration(double fallback)
        {
            double dur = fallback;
            if (i < s.Length && s[i] == '=')
            {
                i++;
                if (TryReadDouble(s, ref i, out double exact) && exact > 0) dur = exact;
            }
            else if (i < s.Length && char.IsDigit(s[i]))
            {
                if (TryReadInt(s, ref i, out int denom) && denom > 0) dur = wholeSteps / denom;
            }
            double add = dur * 0.5;
            while (i < s.Length && s[i] == '.')
            {
                dur += add;
                add *= 0.5;
                i++;
            }
            return dur;
        }

        int ReadPitch(char noteChar)
        {
            int pc = LetterPitchClass(noteChar);
            int acc = 0;
            while (i < s.Length && (s[i] is '+' or '#' or '-'))
            {
                acc += s[i] == '-' ? -1 : 1;
                i++;
            }
            return Math.Clamp((octave + 1) * 12 + pc + acc, 0, 127);
        }

        void PlaceNote(int pitch, double start, double totalSteps)
        {
            if (placed >= MaxNotesPerChannel) return;
            int step = Math.Max(0, (int)Math.Round(start));
            int len = Math.Max(1, (int)Math.Round(totalSteps * Math.Clamp(gate, 1, 8) / 8.0));
            var note = new Note { Step = step, Length = len, Pitch = pitch, Volume = Math.Clamp(volume, 0, 15), Instrument = curInst };
            ch.Place(note, spec.Polyphony);
            placed++;
            anyNoteYet = true;
        }

        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c) || c == '|' || c == ';') { i++; continue; }

            char lo = char.ToLowerInvariant(c);

            // Octave shift
            if (c == '>') { octave = Math.Clamp(octave + (octaveRev ? -1 : 1), 0, 8); i++; continue; }
            if (c == '<') { octave = Math.Clamp(octave + (octaveRev ? 1 : -1), 0, 8); i++; continue; }

            // Octave set: o4
            if (lo == 'o')
            {
                i++;
                if (TryReadInt(s, ref i, out int o)) octave = Math.Clamp(o, 0, 8);
                continue;
            }

            // Default length: l8 or l=2
            if (lo == 'l')
            {
                i++;
                defaultLen = ReadDuration(defaultLen);
                continue;
            }

            // Tempo: t150
            if (lo == 't')
            {
                i++;
                if (TryReadDouble(s, ref i, out double bpm) && bpm >= 20 && bpm <= 400)
                {
                    if (!bpmLocked) { song.Bpm = bpm; bpmLocked = true; }
                    else if (Math.Abs(song.Bpm - bpm) > 0.5)
                        warnings.Add($"tempo change t{bpm:0.#} ignored (song BPM is {song.Bpm:0.#})");
                }
                continue;
            }

            // Volume: v0..15
            if (lo == 'v')
            {
                i++;
                if (TryReadInt(s, ref i, out int v)) volume = Math.Clamp(v, 0, 15);
                continue;
            }

            // Quantize / gate: q1..8
            if (lo == 'q')
            {
                i++;
                if (TryReadInt(s, ref i, out int q)) gate = Math.Clamp(q, 1, 8);
                continue;
            }

            // Instrument / channel attributes: @1, @"FM Synth", @vol(0.8), @pan(-0.5)
            if (c == '@')
            {
                i++;
                if (i < s.Length && (s[i] is '"' or '\''))
                {
                    char quote = s[i++];
                    int st = i;
                    while (i < s.Length && s[i] != quote) i++;
                    string name = s[st..i];
                    if (i < s.Length) i++;
                    ApplyInstrumentByName(name, song, ch, ref curInst, anyNoteYet, warnings);
                }
                else if (i < s.Length && char.IsDigit(s[i]))
                {
                    if (TryReadInt(s, ref i, out int id))
                    {
                        var found = song.FindInstrument(id);
                        if (found != null)
                        {
                            if (!anyNoteYet) { ch.Instrument = found.Id; curInst = null; }
                            else curInst = found.Id == ch.Instrument ? null : found.Id;
                        }
                        else warnings.Add($"channel {chIndex}: unknown instrument @{id}");
                    }
                }
                else if (MatchWord(s, ref i, "vol"))
                {
                    if (TryReadParenDouble(s, ref i, out double v)) ch.Volume = Math.Clamp(v, 0, 2);
                }
                else if (MatchWord(s, ref i, "pan"))
                {
                    if (TryReadParenDouble(s, ref i, out double p)) ch.Pan = Math.Clamp(p, -1, 1);
                }
                else
                {
                    // Read bare identifier like @Kick
                    int st = i;
                    while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                    if (i > st) ApplyInstrumentByName(s[st..i], song, ch, ref curInst, anyNoteYet, warnings);
                }
                continue;
            }

            // Rest: r4, r8., r=2
            if (lo == 'r')
            {
                i++;
                double dur = ReadDuration(defaultLen);
                while (i < s.Length && (s[i] is '&' or '^'))
                {
                    i++;
                    if (i < s.Length && char.ToLowerInvariant(s[i]) == 'r') i++;
                    dur += ReadDuration(defaultLen);
                }
                cursor += dur;
                continue;
            }

            // Direct MIDI note: n60, n60:4 or n60,4
            if (lo == 'n')
            {
                i++;
                if (TryReadInt(s, ref i, out int midi))
                {
                    double dur = defaultLen;
                    if (i < s.Length && (s[i] is ':' or '='))
                    {
                        i++;
                        if (TryReadDouble(s, ref i, out double exact) && exact > 0) dur = exact;
                    }
                    PlaceNote(Math.Clamp(midi, 0, 127), cursor, dur);
                    cursor += dur;
                }
                continue;
            }

            // Polyphonic chord: (c e g)4 or (c e g > c <)2.
            if (c == '(')
            {
                i++;
                var pitches = new List<int>();
                int savedOct = octave;
                while (i < s.Length && s[i] != ')')
                {
                    char cc = s[i];
                    if (char.IsWhiteSpace(cc)) { i++; continue; }
                    if (cc == '>') { octave = Math.Clamp(octave + (octaveRev ? -1 : 1), 0, 8); i++; continue; }
                    if (cc == '<') { octave = Math.Clamp(octave + (octaveRev ? 1 : -1), 0, 8); i++; continue; }
                    if (char.ToLowerInvariant(cc) == 'o') { i++; if (TryReadInt(s, ref i, out int o)) octave = Math.Clamp(o, 0, 8); continue; }
                    if (LetterPitchClass(cc) >= 0) { i++; pitches.Add(ReadPitch(cc)); continue; }
                    i++;
                }
                if (i < s.Length && s[i] == ')') i++;
                octave = savedOct;
                double dur = ReadDuration(defaultLen);
                while (i < s.Length && (s[i] is '&' or '^'))
                {
                    i++;
                    dur += ReadDuration(defaultLen);
                }
                foreach (int p in pitches.Distinct()) PlaceNote(p, cursor, dur);
                cursor += dur;
                continue;
            }

            // Note: c..b
            if (LetterPitchClass(lo) >= 0)
            {
                i++;
                int pitch = ReadPitch(lo);
                double dur = ReadDuration(defaultLen);
                // Ties: c4&c8 or c4^8
                while (i < s.Length)
                {
                    int save = i;
                    while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                    if (i >= s.Length || (s[i] != '&' && s[i] != '^')) { i = save; break; }
                    i++;
                    while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                    if (i < s.Length && LetterPitchClass(s[i]) >= 0)
                    {
                        char nextNote = s[i++];
                        int nextPitch = ReadPitch(nextNote);
                        if (nextPitch != pitch)
                        {
                            // Different pitch after &: rewind and let it parse as the next note
                            i = save + 1;
                            break;
                        }
                    }
                    dur += ReadDuration(defaultLen);
                }
                PlaceNote(pitch, cursor, dur);
                cursor += dur;
                continue;
            }

            // Unknown character: skip safely
            i++;
        }

        notesPlaced = placed;
        return (int)Math.Ceiling(cursor);
    }

    static void ApplyInstrumentByName(string name, Song song, Channel ch, ref int? curInst, bool anyNoteYet, List<string> warnings)
    {
        var found = song.FindInstrument(name)
            ?? song.Instruments.FirstOrDefault(ins => ins.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
        if (found != null)
        {
            if (!anyNoteYet) { ch.Instrument = found.Id; curInst = null; }
            else curInst = found.Id == ch.Instrument ? null : found.Id;
        }
        else warnings.Add($"unknown instrument @\"{name}\"");
    }

    static bool MatchWord(string s, ref int i, string word)
    {
        if (i + word.Length > s.Length) return false;
        if (!s.AsSpan(i, word.Length).Equals(word, StringComparison.OrdinalIgnoreCase)) return false;
        i += word.Length;
        return true;
    }

    static bool TryReadParenDouble(string s, ref int i, out double val)
    {
        val = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        bool paren = i < s.Length && s[i] == '(';
        if (paren) i++;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        bool ok = TryReadDouble(s, ref i, out val);
        if (paren)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            if (i < s.Length && s[i] == ')') i++;
        }
        return ok;
    }

    static bool TryReadInt(string s, ref int i, out int val)
    {
        val = 0;
        int start = i;
        if (i < s.Length && s[i] == '-') i++;
        while (i < s.Length && char.IsDigit(s[i])) i++;
        return i > start && int.TryParse(s[start..i], NumberStyles.Integer, CultureInfo.InvariantCulture, out val);
    }

    static bool TryReadDouble(string s, ref int i, out double val)
    {
        val = 0;
        int start = i;
        if (i < s.Length && s[i] == '-') i++;
        bool dot = false;
        while (i < s.Length && (char.IsDigit(s[i]) || (!dot && s[i] == '.')))
        {
            if (s[i] == '.') dot = true;
            i++;
        }
        return i > start && double.TryParse(s[start..i], NumberStyles.Float, CultureInfo.InvariantCulture, out val);
    }

    // ------------------------------------------------------------------ Export Song -> MML

    /// <summary>Export a song (or a single channel when <paramref name="channelIndex"/> is given) as readable, lossless MML.</summary>
    public static string Export(Song song, ConsoleTemplate con, int? channelIndex = null)
    {
        var sb = new StringBuilder();
        int spb = Math.Max(1, song.StepsPerBeat);
        int barSteps = spb * 4;

        sb.AppendLine($"#title {song.Name}");
        sb.AppendLine($"#console {con.Id}");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"#bpm {song.Bpm:0.##}"));
        if (spb != 4) sb.AppendLine($"#stepsPerBeat {spb}");
        if (!song.Loop) sb.AppendLine("#loop false");
        if (song.EchoEnabled) sb.AppendLine("#echo true");
        sb.AppendLine();

        int first = channelIndex ?? 0;
        int last = channelIndex ?? (song.Channels.Count - 1);
        for (int c = first; c <= last && c < song.Channels.Count; c++)
        {
            var ch = song.Channels[c];
            if (channelIndex == null && ch.Notes.Count == 0) continue;
            var defInst = song.FindInstrument(ch.Instrument);
            string chTag = c < 26 ? ((char)('A' + c)).ToString() : $"ch{c}:";
            sb.AppendLine($"; Channel {c}: {ch.Name} ({defInst?.Name ?? $"#{ch.Instrument}"})");

            var tokens = new List<string>();
            if (defInst != null) tokens.Add($"@\"{defInst.Name}\"");
            if (Math.Abs(ch.Volume - 1.0) > 0.01) tokens.Add(string.Create(CultureInfo.InvariantCulture, $"@vol({ch.Volume:0.##})"));
            if (Math.Abs(ch.Pan) > 0.01) tokens.Add(string.Create(CultureInfo.InvariantCulture, $"@pan({ch.Pan:0.##})"));

            int curOct = -1, curVol = -1, curInst = ch.Instrument;
            int pos = 0;

            // Group notes by start step so polyphonic chords emit cleanly as (c e g)
            var groups = ch.Notes
                .OrderBy(n => n.Step).ThenBy(n => n.Pitch)
                .GroupBy(n => n.Step)
                .ToList();

            for (int gIdx = 0; gIdx < groups.Count; gIdx++)
            {
                var grp = groups[gIdx].ToList();
                int step = grp[0].Step;

                if (step > pos)
                {
                    EmitRest(tokens, step - pos, barSteps);
                    pos = step;
                }

                // If next group starts before this note ends, we still advance by min(len, nextStep - step)
                int nextStep = gIdx + 1 < groups.Count ? groups[gIdx + 1].Key : int.MaxValue;
                var firstNote = grp[0];

                int noteInst = firstNote.Instrument ?? ch.Instrument;
                if (noteInst != curInst)
                {
                    var ins = song.FindInstrument(noteInst);
                    tokens.Add(ins != null ? $"@\"{ins.Name}\"" : $"@{noteInst}");
                    curInst = noteInst;
                }

                int vol = Math.Clamp(firstNote.Volume, 0, 15);
                if (vol != curVol) { tokens.Add($"v{vol}"); curVol = vol; }

                int dur = Math.Max(1, firstNote.Length);
                if (nextStep < step + dur) dur = Math.Max(1, nextStep - step);

                if (grp.Count == 1)
                {
                    int oct = firstNote.Pitch / 12 - 1;
                    if (oct != curOct) { tokens.Add($"o{oct}"); curOct = oct; }
                    tokens.Add(SharpNames[firstNote.Pitch % 12] + FormatLength(dur, barSteps));
                }
                else
                {
                    var chord = new StringBuilder("(");
                    int localOct = curOct;
                    for (int k = 0; k < grp.Count; k++)
                    {
                        int p = grp[k].Pitch;
                        int oct = p / 12 - 1;
                        if (localOct < 0) { tokens.Add($"o{oct}"); curOct = localOct = oct; }
                        else
                        {
                            while (localOct < oct) { chord.Append('>'); localOct++; }
                            while (localOct > oct) { chord.Append('<'); localOct--; }
                        }
                        if (k > 0) chord.Append(' ');
                        chord.Append(SharpNames[p % 12]);
                    }
                    chord.Append(')').Append(FormatLength(dur, barSteps));
                    tokens.Add(chord.ToString());
                }

                pos = step + dur;
                if (pos % barSteps == 0 && gIdx + 1 < groups.Count) tokens.Add("|");
            }

            // Wrap cleanly into lines of ~18 tokens or at bar boundaries
            var line = new StringBuilder(chTag).Append(' ');
            int count = 0;
            foreach (var tok in tokens)
            {
                if (tok == "|")
                {
                    line.Append('|');
                    if (count >= 12)
                    {
                        sb.AppendLine(line.ToString().TrimEnd());
                        line.Clear().Append(chTag).Append(' ');
                        count = 0;
                    }
                    else line.Append(' ');
                    continue;
                }
                line.Append(tok).Append(' ');
                count++;
                if (count >= 20)
                {
                    sb.AppendLine(line.ToString().TrimEnd());
                    line.Clear().Append(chTag).Append(' ');
                    count = 0;
                }
            }
            if (count > 0) sb.AppendLine(line.ToString().TrimEnd());
            sb.AppendLine();
        }

        return sb.ToString();
    }

    static void EmitRest(List<string> tokens, int steps, int barSteps)
    {
        while (steps > 0)
        {
            int take = Math.Min(steps, barSteps);
            tokens.Add("r" + FormatLength(take, barSteps));
            steps -= take;
        }
    }

    /// <summary>Formats a step count as a clean MML length suffix (1, 2, 4, 8, 16, dotted 2./4./8., or exact =steps).</summary>
    static string FormatLength(int steps, int barSteps)
    {
        if (steps <= 0) return "=1";
        // Exact standard denominator: barSteps / denom == steps
        if (barSteps % steps == 0)
        {
            int denom = barSteps / steps;
            if (denom is 1 or 2 or 3 or 4 or 6 or 8 or 12 or 16 or 24 or 32 or 48 or 64)
                return denom.ToString(CultureInfo.InvariantCulture);
        }
        // Dotted note: steps == 3/2 * (barSteps / denom)  =>  2 * steps == 3 * (barSteps / denom)
        if ((steps * 2) % 3 == 0)
        {
            int baseSteps = (steps * 2) / 3;
            if (baseSteps > 0 && barSteps % baseSteps == 0)
            {
                int denom = barSteps / baseSteps;
                if (denom is 1 or 2 or 4 or 8 or 16 or 32)
                    return denom.ToString(CultureInfo.InvariantCulture) + ".";
            }
        }
        return "=" + steps.ToString(CultureInfo.InvariantCulture);
    }
}
