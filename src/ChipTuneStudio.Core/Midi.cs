using System.Text;

namespace ChipTuneStudio.Core;

// Standard MIDI File support: a reader (format 0 / 1), a writer (format 1), export of a song as a MIDI file and
// import of a MIDI file as a new song for any console (General MIDI programs and drum notes are mapped to the
// console's own instruments by name).

public sealed class MidiNote
{
    public long Tick { get; set; }
    public long Duration { get; set; }
    /// <summary>MIDI channel 0..15 (9 = the General MIDI drum channel "10").</summary>
    public int Channel { get; set; }
    /// <summary>Track index in the file (0-based).</summary>
    public int Track { get; set; }
    public int Pitch { get; set; }
    public int Velocity { get; set; }
}

/// <summary>The musical content of a Standard MIDI File.</summary>
public sealed class MidiFile
{
    public const int MaxNotes = 1_000_000;

    public int Format { get; private set; }
    /// <summary>Ticks per quarter note.</summary>
    public int Ppq { get; private set; } = 480;
    public List<string> TrackNames { get; } = new();
    public List<MidiNote> Notes { get; } = new();
    /// <summary>Tempo changes: tick and microseconds per quarter note.</summary>
    public List<(long Tick, int MicrosPerQuarter)> Tempos { get; } = new();
    public (int Numerator, int Denominator)? TimeSignature { get; private set; }
    /// <summary>First program change of each (track, channel).</summary>
    public Dictionary<(int Track, int Channel), int> Programs { get; } = new();
    public long LengthTicks { get; private set; }

    public static MidiFile Load(string path) => Read(File.ReadAllBytes(path));

    /// <summary>Parse a Standard MIDI File. Throws InvalidDataException with a readable message for anything it cannot read.</summary>
    public static MidiFile Read(byte[] d)
    {
        if (d == null || d.Length < 14 || d[0] != 'M' || d[1] != 'T' || d[2] != 'h' || d[3] != 'd')
            throw new InvalidDataException("Not a MIDI file (it does not start with an 'MThd' header)");
        static int U32(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];
        int headerLen = U32(d, 4);
        if (headerLen < 6 || 8L + headerLen > d.Length) throw new InvalidDataException("The MIDI header is damaged");
        var f = new MidiFile { Format = (d[8] << 8) | d[9] };
        int division = (d[12] << 8) | d[13];
        if (f.Format > 1) throw new InvalidDataException($"MIDI file format {f.Format} is not supported (only format 0 and 1)");
        if ((division & 0x8000) != 0) throw new InvalidDataException("This MIDI file uses SMPTE time code timing, which is not supported (only ticks per quarter note)");
        if (division == 0) throw new InvalidDataException("The MIDI header has a time division of 0");
        f.Ppq = division;

        int pos = 8 + headerLen, track = 0;
        while (pos + 8 <= d.Length)
        {
            bool isTrack = d[pos] == 'M' && d[pos + 1] == 'T' && d[pos + 2] == 'r' && d[pos + 3] == 'k';
            long len = (uint)U32(d, pos + 4);
            pos += 8;
            if (pos + len > d.Length) throw new InvalidDataException($"The MIDI file is truncated: track {track + 1} says it is {len} bytes long but only {d.Length - pos} bytes are left");
            if (isTrack) f.ReadTrack(d, pos, pos + (int)len, track++);
            pos += (int)len;
        }
        if (track == 0) throw new InvalidDataException("The MIDI file has no tracks");
        f.Tempos.Sort((a, b) => a.Tick.CompareTo(b.Tick));
        f.Notes.Sort((a, b) => a.Tick != b.Tick ? a.Tick.CompareTo(b.Tick) : a.Pitch.CompareTo(b.Pitch));
        return f;
    }

    void ReadTrack(byte[] d, int pos, int end, int track)
    {
        string where = $"track {track + 1}";
        int Byte() => pos < end ? d[pos++] : throw new InvalidDataException($"The MIDI file is damaged: unexpected end of {where}");
        long Vlq()
        {
            long v = 0;
            for (int i = 0; i < 4; i++)
            {
                int b = Byte();
                v = (v << 7) | (uint)(b & 0x7F);
                if ((b & 0x80) == 0) return v;
            }
            throw new InvalidDataException($"The MIDI file is damaged: a variable-length number in {where} is too long");
        }
        void Skip(long n)
        {
            if (n < 0 || pos + n > end) throw new InvalidDataException($"The MIDI file is damaged: an event in {where} runs past the end of the track");
            pos += (int)n;
        }

        long tick = 0;
        int status = 0;
        string name = "";
        var open = new Dictionary<int, List<MidiNote>>(); // channel * 128 + pitch -> sounding notes (oldest first)
        while (pos < end)
        {
            tick += Vlq();
            int b = Byte();
            if (b == 0xFF)
            {
                int type = Byte();
                long len = Vlq();
                if (pos + len > end) throw new InvalidDataException($"The MIDI file is damaged: a meta event in {where} runs past the end of the track");
                if (type == 0x51 && len >= 3)
                {
                    int us = (d[pos] << 16) | (d[pos + 1] << 8) | d[pos + 2];
                    if (us > 0) Tempos.Add((tick, us));
                }
                else if (type == 0x58 && len >= 2 && TimeSignature == null && d[pos] > 0 && d[pos + 1] < 7) TimeSignature = (d[pos], 1 << d[pos + 1]);
                else if (type == 0x03 && name.Length == 0) name = Encoding.Latin1.GetString(d, pos, (int)Math.Min(len, 200)).Trim('\0', ' ');
                pos += (int)len;
                if (type == 0x2F) break;
                continue;
            }
            if (b == 0xF0 || b == 0xF7) { Skip(Vlq()); continue; }
            if (b >= 0xF1) { Skip(b == 0xF2 ? 2 : b is 0xF1 or 0xF3 ? 1 : 0); continue; }
            int d1;
            if ((b & 0x80) != 0) { status = b; d1 = Byte(); }
            else
            {
                if (status == 0) throw new InvalidDataException($"The MIDI file is damaged: {where} has data without a status byte");
                d1 = b;
            }
            int kind = status & 0xF0, ch = status & 0x0F;
            int d2 = kind is 0xC0 or 0xD0 ? 0 : Byte();
            d1 &= 0x7F; d2 &= 0x7F;
            if (kind == 0x90 && d2 > 0)
            {
                if (Notes.Count >= MaxNotes) throw new InvalidDataException($"The MIDI file has more than {MaxNotes} notes");
                var n = new MidiNote { Tick = tick, Channel = ch, Track = track, Pitch = d1, Velocity = d2, Duration = -1 };
                Notes.Add(n);
                if (!open.TryGetValue(ch * 128 + d1, out var list)) open[ch * 128 + d1] = list = new List<MidiNote>();
                list.Add(n);
            }
            else if (kind == 0x80 || kind == 0x90)
            {
                if (open.TryGetValue(ch * 128 + d1, out var list) && list.Count > 0)
                {
                    list[0].Duration = Math.Max(0, tick - list[0].Tick);
                    list.RemoveAt(0);
                }
            }
            else if (kind == 0xC0) Programs.TryAdd((track, ch), d1);
        }
        foreach (var list in open.Values)
            foreach (var n in list) n.Duration = Math.Max(0, tick - n.Tick); // notes never switched off end with the track
        while (TrackNames.Count <= track) TrackNames.Add("");
        TrackNames[track] = name;
        if (tick > LengthTicks) LengthTicks = tick;
    }
}

public sealed class MidiImportOptions
{
    public string ConsoleId { get; set; } = Consoles.StudioId;
    /// <summary>Steps per beat of the new song; 0 = choose automatically (4, or finer when the file needs it).</summary>
    public int StepsPerBeat { get; set; }
    /// <summary>Studio console drum kit for MIDI channel 10: "default", "808" or "909".</summary>
    public string Kit { get; set; } = "default";
    /// <summary>Only these tracks (1-based numbers); null = all.</summary>
    public List<int>? Tracks { get; set; }
    /// <summary>Only these MIDI channels (1..16); null = all.</summary>
    public List<int>? Channels { get; set; }
    /// <summary>Song name (default: the first track name, else "MIDI import").</summary>
    public string? Name { get; set; }
}

public sealed class MidiPartReport
{
    /// <summary>Track number in the file (1-based).</summary>
    public int Track { get; set; }
    public string TrackName { get; set; } = "";
    /// <summary>MIDI channel 1..16.</summary>
    public int MidiChannel { get; set; }
    /// <summary>General MIDI program 0..127, or null for the drum channel.</summary>
    public int? Program { get; set; }
    public int Notes { get; set; }
    /// <summary>Console channel(s) the part went to; null = skipped.</summary>
    public string? Channel { get; set; }
    public string? Instrument { get; set; }
    public int Imported { get; set; }
    /// <summary>Notes left out (more notes at once than the channel can play, unmapped drums, beyond the length limit).</summary>
    public int Dropped { get; set; }
    /// <summary>Notes moved by octaves into the channel's range.</summary>
    public int Shifted { get; set; }
    public string? Note { get; set; }
}

public sealed class MidiImportReport
{
    public string Console { get; set; } = "";
    public int Format { get; set; }
    public int Ppq { get; set; }
    public double Bpm { get; set; }
    public int StepsPerBeat { get; set; }
    public int LengthSteps { get; set; }
    public int NotesInFile { get; set; }
    public int NotesImported { get; set; }
    public int NotesDropped { get; set; }
    public int NotesShifted { get; set; }
    public List<MidiPartReport> Parts { get; set; } = new();
    public List<string> Warnings { get; set; } = new();

    public string Summary() =>
        $"{NotesImported} of {NotesInFile} notes on {Parts.Count(p => p.Channel != null)} of {Parts.Count} parts" +
        (NotesDropped > 0 ? $", {NotesDropped} dropped" : "") + (NotesShifted > 0 ? $", {NotesShifted} octave-shifted" : "");
}

public sealed class MidiExportReport
{
    public int Tracks { get; set; }
    public int Notes { get; set; }
    public int DrumNotes { get; set; }
    public int Bytes { get; set; }
    public List<string> TrackSummary { get; set; } = new();
}

public static class Midi
{
    public const int ExportPpq = 480;

    /// <summary>Kit pieces in priority order (an earlier piece wins a step on a monophonic drum channel).</summary>
    public static readonly string[] Pieces = { "kick", "snare", "clap", "rim", "tom_low", "tom_mid", "tom_hi", "crash", "open_hat", "hat", "ride", "shaker", "cowbell", "clave" };
    static readonly int[] PieceGm = { 36, 38, 39, 37, 41, 45, 48, 49, 46, 42, 51, 70, 56, 75 };
    static readonly Dictionary<string, string> Fallback = new()
    {
        ["clap"] = "snare", ["rim"] = "snare", ["ride"] = "hat", ["shaker"] = "hat", ["open_hat"] = "hat", ["crash"] = "open_hat",
        ["cowbell"] = "rim", ["clave"] = "rim",
    };

    /// <summary>General MIDI percussion key -> kit piece (null = no equivalent).</summary>
    public static string? PieceOfGmNote(int note) => note switch
    {
        35 or 36 => "kick", 37 => "rim", 38 or 40 => "snare", 39 => "clap", 41 or 43 => "tom_low", 45 or 47 => "tom_mid", 48 or 50 => "tom_hi",
        42 or 44 => "hat", 46 => "open_hat", 49 or 52 or 55 or 57 => "crash", 51 or 53 or 59 => "ride", 54 or 69 or 70 or 82 => "shaker",
        56 => "cowbell", 75 or 76 or 77 => "clave", _ => null,
    };

    public static int GmNoteOfPiece(string piece) => Array.IndexOf(Pieces, piece) is >= 0 and var i ? PieceGm[i] : 37;

    static string Norm(string? s) => new string((s ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>Kit piece an instrument is, judged by its drum patch or its name; "tom" = a tom without low / mid / hi; null = not a drum.</summary>
    public static string? PieceOf(Instrument? i)
    {
        if (i == null) return null;
        string n = Norm(i.Name);
        if (i.Drum is { } d)
        {
            string t = (d.Type ?? "").ToLowerInvariant();
            if (t == "openhat") return "open_hat";
            if (t == "tom") return n.Contains("low") ? "tom_low" : n.Contains("hi") ? "tom_hi" : n.Contains("mid") ? "tom_mid" : "tom";
            if (Array.IndexOf(Pieces, t) >= 0) return t;
        }
        if (i.DefaultNote == null) return null;
        if (n.Contains("kick") || n.Contains("bassdrum")) return "kick";
        if (n.Contains("snare")) return "snare";
        if (n.Contains("clap")) return "clap";
        if (n.Contains("rim")) return "rim";
        if (n.Contains("openhat")) return "open_hat";
        if (n.Contains("hat")) return "hat";
        if (n.Contains("tomlow") || n.Contains("lowtom")) return "tom_low";
        if (n.Contains("tommid") || n.Contains("midtom")) return "tom_mid";
        if (n.Contains("tomhi") || n.Contains("hitom")) return "tom_hi";
        if (n.Contains("tom")) return "tom";
        if (n.Contains("crash") || n.Contains("cymbal")) return "crash";
        if (n.Contains("ride")) return "ride";
        if (n.Contains("shaker") || n.Contains("maracas")) return "shaker";
        if (n.Contains("cowbell")) return "cowbell";
        if (n.Contains("clave")) return "clave";
        return null;
    }

    /// <summary>Is an instrument made 'for' a channel kind usable on a channel of that kind ("opl2" on "opl2+opl4" ...)?</summary>
    public static bool KindOk(string? instFor, string kind) =>
        string.IsNullOrEmpty(instFor) || instFor == kind || kind.Split('+').Contains(instFor) || instFor.Split('+').Contains(kind);

    static bool IsDrumRole(ChannelSpec s) => s.Role.StartsWith("drum", StringComparison.OrdinalIgnoreCase) || s.Role.StartsWith("perc", StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ General MIDI program tables

    /// <summary>The 16 General MIDI program families (program / 8).</summary>
    public static readonly string[] Families =
    {
        "piano", "chromatic percussion", "organ", "guitar", "bass", "strings", "ensemble", "brass",
        "reed", "pipe", "synth lead", "synth pad", "synth effects", "ethnic", "percussive", "sound effects",
    };

    // instrument-name keywords tried in order for each family (first instrument of the console that matches wins)
    static readonly string[][] FamilyWords =
    {
        new[] { "piano", "keys", "pluck", "lead" },
        new[] { "vibes", "bell", "marimba", "musicbox", "pluck", "keys" },
        new[] { "organ", "pad", "lead" },
        new[] { "guitar", "harp", "pluck", "keys", "lead" },
        new[] { "bass" },
        new[] { "strings", "string", "pad", "lead" },
        new[] { "strings", "choir", "string", "pad", "lead" },
        new[] { "brass", "saw", "lead" },
        new[] { "softlead", "sax", "reed", "brass", "lead" },
        new[] { "flute", "whistle", "softlead", "lead" },
        new[] { "squarelead", "lead" },
        new[] { "pad", "strings", "choir", "lead" },
        new[] { "glass", "pad", "bell", "lead" },
        new[] { "koto", "pluck", "harp", "lead" },
        new[] { "steel", "bell", "marimba", "pluck" },
        new[] { "blip", "laser", "lead" },
    };

    // console-channel roles a family prefers
    static readonly string[][] FamilyRoles =
    {
        new[] { "keys", "chords", "harmony", "pad", "pad2" }, new[] { "arp", "keys", "harmony", "chords" }, new[] { "chords", "keys", "pad", "pad2", "harmony" },
        new[] { "chords", "keys", "arp", "harmony" }, new[] { "bass", "sub" }, new[] { "pad", "pad2", "chords", "harmony" }, new[] { "pad", "pad2", "chords", "harmony" },
        new[] { "lead", "harmony", "chords" }, new[] { "lead", "harmony" }, new[] { "lead", "harmony" }, new[] { "lead", "harmony" }, new[] { "pad", "pad2", "chords" },
        new[] { "fx", "pad", "pad2" }, new[] { "arp", "keys", "harmony" }, new[] { "arp", "fx", "keys" }, new[] { "fx" },
    };

    // instrument-name keyword -> General MIDI program (export); first match wins
    static readonly (string Word, int Program)[] ProgramWords =
    {
        ("epiano", 4), ("tinepiano", 4), ("piano", 0), ("clav", 7), ("musicbox", 10), ("vibes", 11), ("marimba", 12), ("tubular", 14), ("bell", 14),
        ("kalimba", 108), ("koto", 107), ("steel", 114), ("organ", 16), ("harmonica", 22), ("guitar", 24), ("harp", 46), ("slapbass", 36),
        ("pickbass", 34), ("subbass", 39), ("bass", 38), ("choir", 52), ("strings", 48), ("string", 48), ("brass", 61), ("flute", 73), ("whistle", 78),
        ("sawlead", 81), ("supersaw", 81), ("lead", 80), ("pad", 89), ("pluck", 24), ("keys", 4), ("arp", 24), ("crystal", 98), ("sweep", 95),
    };

    /// <summary>General MIDI program for an instrument of a song (by its name, else by the role of the channel it plays on).</summary>
    public static int ProgramOf(Instrument? inst, string role)
    {
        string n = Norm(inst?.Name);
        foreach (var (word, program) in ProgramWords)
            if (n.Contains(word)) return program;
        return role.ToLowerInvariant() switch { "bass" or "sub" => 38, "pad" or "pad2" => 89, "chords" or "keys" => 4, "arp" => 24, _ => 80 };
    }

    /// <summary>The console's instrument for a General MIDI program on a channel of the given kind (null = nothing melodic fits that channel).</summary>
    public static Instrument? InstrumentFor(Song song, ChannelSpec spec, int program)
    {
        var usable = song.Instruments.Where(i => i != null && PieceOf(i) == null && i.DefaultNote == null && KindOk(i.For, spec.Kind)).ToList();
        if (usable.Count == 0) return null;
        foreach (string word in FamilyWords[Math.Clamp(program, 0, 127) / 8])
            if (usable.FirstOrDefault(i => Norm(i.Name).Contains(word)) is { } hit) return hit;
        return usable.FirstOrDefault(i => string.Equals(i.Name, spec.DefaultInstrument, StringComparison.OrdinalIgnoreCase)) ?? usable[0];
    }

    // ------------------------------------------------------------------ export

    static void Vlq(List<byte> o, long v)
    {
        v = Math.Clamp(v, 0, 0x0FFFFFFF);
        int n = v >= 1 << 21 ? 4 : v >= 1 << 14 ? 3 : v >= 1 << 7 ? 2 : 1;
        for (int i = n - 1; i >= 0; i--) o.Add((byte)((int)((v >> (7 * i)) & 0x7F) | (i > 0 ? 0x80 : 0)));
    }

    static void Chunk(List<byte> file, string id, List<byte> body)
    {
        file.AddRange(Encoding.ASCII.GetBytes(id));
        file.Add((byte)(body.Count >> 24)); file.Add((byte)(body.Count >> 16)); file.Add((byte)(body.Count >> 8)); file.Add((byte)body.Count);
        file.AddRange(body);
    }

    static List<byte> TrackBytes(List<(long Tick, int Order, byte[] Data)> events, long endTick)
    {
        var o = new List<byte>();
        long at = 0;
        foreach (var e in events.OrderBy(e => e.Tick).ThenBy(e => e.Order))
        {
            Vlq(o, e.Tick - at);
            o.AddRange(e.Data);
            at = e.Tick;
        }
        Vlq(o, Math.Max(0, endTick - at));
        o.AddRange(new byte[] { 0xFF, 0x2F, 0x00 });
        return o;
    }

    static byte[] Meta(int type, byte[] data)
    {
        var o = new List<byte> { 0xFF, (byte)type };
        Vlq(o, data.Length);
        o.AddRange(data);
        return o.ToArray();
    }

    static byte[] Text(string s) => Encoding.Latin1.GetBytes(new string((s ?? "").Select(c => c < 256 ? c : '?').ToArray()));

    /// <summary>
    /// The song as a Standard MIDI File (format 1, 480 ticks per quarter note): a tempo track plus one track per channel
    /// that has notes. Melodic channels get their own MIDI channel with a General MIDI program guessed from the instrument
    /// name, volume (CC 7) and pan (CC 10); drum hits go to MIDI channel 10 as General MIDI percussion keys.
    /// Not exported: the instrument sounds themselves, effects, automation, per-note pan and the loop flag.
    /// </summary>
    public static byte[] Export(Song song, ConsoleTemplate con, out MidiExportReport report)
    {
        report = new MidiExportReport();
        int spb = Math.Max(1, song.StepsPerBeat);
        long Tick(double step) => (long)Math.Round(step * ExportPpq / spb);
        long end = Tick(Math.Max(1, song.LengthSteps));
        double bpm = double.IsFinite(song.Bpm) ? Math.Clamp(song.Bpm, 4, 2000) : 120;
        int us = (int)Math.Clamp(Math.Round(60_000_000.0 / bpm), 1, 0xFFFFFF);

        var tracks = new List<List<byte>>();
        var tempo = new List<(long, int, byte[])>
        {
            (0, 0, Meta(0x03, Text(song.Name))),
            (0, 1, Meta(0x51, new[] { (byte)(us >> 16), (byte)(us >> 8), (byte)us })),
            (0, 2, Meta(0x58, new byte[] { 4, 2, 24, 8 })),
        };
        tracks.Add(TrackBytes(tempo, end));

        int nextChannel = 0;
        for (int c = 0; c < song.Channels.Count; c++)
        {
            var ch = song.Channels[c];
            if (ch?.Notes == null) continue;
            var notes = ch.Notes.Where(n => n != null && n.Length > 0 && n.Step >= 0 && n.Step < song.LengthSteps).ToList();
            if (notes.Count == 0) continue;
            var spec = c < con.Channels.Length ? con.Channels[c] : null;
            var channelInst = song.FindInstrument(ch.Instrument);
            int midiCh = nextChannel;
            nextChannel = (nextChannel + 1) % 16;
            if (nextChannel == 9) nextChannel = 10;

            var ev = new List<(long, int, byte[])> { (0, 0, Meta(0x03, Text(string.IsNullOrEmpty(ch.Name) ? spec?.Name ?? $"Channel {c + 1}" : ch.Name))) };
            int melodic = 0, drums = 0;
            foreach (var n in notes)
            {
                var inst = n.Instrument is int id ? song.FindInstrument(id) ?? channelInst : channelInst;
                string? piece = PieceOf(inst);
                int outCh = midiCh, pitch = Math.Clamp(n.Pitch, 0, 127);
                if (piece != null)
                {
                    if (piece == "tom")
                    {
                        int off = n.Pitch - (inst!.DefaultNote ?? n.Pitch);
                        piece = off < -2 ? "tom_low" : off > 2 ? "tom_hi" : "tom_mid";
                    }
                    outCh = 9; pitch = GmNoteOfPiece(piece); drums++;
                }
                else melodic++;
                int vel = Math.Clamp(n.Velocity ?? (int)Math.Round(Math.Clamp(n.Volume, 0, 15) / 15.0 * 127), 1, 127);
                long on = Tick(n.Step), off2 = Math.Max(on + 1, Tick(Math.Min(n.End, song.LengthSteps)));
                ev.Add((on, 2, new[] { (byte)(0x90 | outCh), (byte)pitch, (byte)vel }));
                ev.Add((off2, 1, new[] { (byte)(0x80 | outCh), (byte)pitch, (byte)0 }));
            }
            if (melodic > 0)
            {
                double vol = double.IsFinite(ch.Volume) ? ch.Volume : 1, pan = spec?.FixedPan ?? (double.IsFinite(ch.Pan) ? ch.Pan : 0);
                ev.Add((0, 0, new[] { (byte)(0xC0 | midiCh), (byte)ProgramOf(channelInst, spec?.Role ?? "") }));
                ev.Add((0, 0, new[] { (byte)(0xB0 | midiCh), (byte)7, (byte)Math.Clamp((int)Math.Round(vol * 100), 0, 127) }));
                ev.Add((0, 0, new[] { (byte)(0xB0 | midiCh), (byte)10, (byte)Math.Clamp((int)Math.Round(64 + pan * 63), 0, 127) }));
            }
            tracks.Add(TrackBytes(ev, end));
            report.Notes += notes.Count; report.DrumNotes += drums;
            report.TrackSummary.Add($"{ch.Name}: {notes.Count} notes" + (melodic > 0 ? $", MIDI channel {midiCh + 1}, program {ProgramOf(channelInst, spec?.Role ?? "")}" : "") + (drums > 0 ? $", {drums} drum hits on channel 10" : ""));
        }

        var file = new List<byte>();
        Chunk(file, "MThd", new List<byte> { 0, 1, (byte)(tracks.Count >> 8), (byte)tracks.Count, (byte)(ExportPpq >> 8), (byte)(ExportPpq & 0xFF) });
        foreach (var t in tracks) Chunk(file, "MTrk", t);
        report.Tracks = tracks.Count;
        report.Bytes = file.Count;
        return file.ToArray();
    }

    // ------------------------------------------------------------------ import

    /// <summary>Steps per beat that keeps the note onsets of a file apart: the coarsest of 4, 6, 8, 12, 16, 24 on which (nearly) all onsets lie.</summary>
    public static int ChooseStepsPerBeat(MidiFile f)
    {
        var onsets = f.Notes.Select(n => n.Tick).Distinct().ToList();
        if (onsets.Count == 0) return 4;
        double tol = f.Ppq / 40.0;
        int best = 4;
        double bestFit = -1;
        foreach (int s in new[] { 4, 6, 8, 12, 16, 24 })
        {
            double grid = (double)f.Ppq / s;
            int ok = onsets.Count(t => Math.Abs(t - Math.Round(t / grid) * grid) <= tol);
            double fit = (double)ok / onsets.Count;
            if (fit >= 0.97) return s;
            if (fit > bestFit + 0.02) { best = s; bestFit = fit; }
        }
        return best;
    }

    sealed class Part
    {
        public int Track, Channel;
        public List<MidiNote> Notes = new();
        public MidiPartReport Report = new();
    }

    sealed record KitPiece(Instrument Inst, int ChannelIndex, int Pitch);

    /// <summary>Kit of a console: piece -> (instrument, drum channel, pitch). kit = "default", "808" or "909" (studio console).</summary>
    static Dictionary<string, KitPiece> BuildKit(Song song, ConsoleTemplate con, string kit)
    {
        var result = new Dictionary<string, KitPiece>();
        var drumChannels = Enumerable.Range(0, con.Channels.Length).Where(i => IsDrumRole(con.Channels[i])).ToList();
        // a chip without a dedicated drum channel (AY: three equal voices) gives its last voice to the drums; two-voice chips keep both for music
        if (drumChannels.Count == 0 && con.Channels.Length >= 3) drumChannels.Add(con.Channels.Length - 1);
        if (drumChannels.Count == 0) return result;
        string prefix = kit is "808" or "909" ? kit + " " : "";
        bool Machine(Instrument i) => i.Name.StartsWith("808 ", StringComparison.Ordinal) || i.Name.StartsWith("909 ", StringComparison.Ordinal);
        var pool = song.Instruments.Where(i => i != null && PieceOf(i) != null).ToList();
        var preferred = pool.Where(i => prefix.Length > 0 ? i.Name.StartsWith(prefix, StringComparison.Ordinal) : !Machine(i)).ToList();

        int Clamp(int ci, int pitch) => Math.Clamp(pitch, con.Channels[ci].MinNote, con.Channels[ci].MaxNote);
        int? ChannelFor(Instrument inst, int? like)
        {
            var ok = drumChannels.Where(ci => KindOk(inst.For, con.Channels[ci].Kind)).ToList();
            if (ok.Count == 0) return null;
            int home = ok.FindIndex(ci => string.Equals(con.Channels[ci].DefaultInstrument, inst.Name, StringComparison.OrdinalIgnoreCase));
            if (like is int l && ok.Contains(l)) return l;
            return home >= 0 ? ok[home] : ok[0];
        }
        KitPiece? Find(string piece, int? like)
        {
            foreach (var list in new[] { preferred, pool })
            {
                var cands = list.Where(i => PieceOf(i) == piece).OrderBy(i => Norm(i.Name) == Norm(piece) ? 0 : 1).ToList();
                foreach (var inst in cands)
                    if (ChannelFor(inst, like) is int ci) return new KitPiece(inst, ci, Clamp(ci, inst.DefaultNote ?? 60));
            }
            return null;
        }

        if (Find("hat", null) is { } hat) result["hat"] = hat;
        // the kick avoids the hat's channel when another drum channel can take it, so kick / snare and hats can sound together
        int? head = null;
        foreach (var list in new[] { preferred, pool })
        {
            foreach (var inst in list.Where(i => PieceOf(i) == "kick"))
            {
                var ok = drumChannels.Where(ci => KindOk(inst.For, con.Channels[ci].Kind)).ToList();
                if (ok.Count == 0) continue;
                int ci = ok.FirstOrDefault(x => !result.TryGetValue("hat", out var h) || x != h.ChannelIndex, ok[0]);
                if (!ok.Contains(ci)) ci = ok[0];
                result["kick"] = new KitPiece(inst, ci, Clamp(ci, inst.DefaultNote ?? 60));
                head = ci;
                break;
            }
            if (head != null) break;
        }
        int? hatChannel = result.TryGetValue("hat", out var hh) ? hh.ChannelIndex : null;
        foreach (string piece in Pieces)
        {
            if (result.ContainsKey(piece)) continue;
            bool hatFamily = piece is "open_hat" or "ride" or "shaker";
            if (Find(piece, hatFamily ? hatChannel : head) is { } got) result[piece] = got;
        }
        // one generic "Tom": three pitches
        if (Find("tom", head) is { } tom)
        {
            int[] offs = tom.Pitch + 4 <= con.Channels[tom.ChannelIndex].MaxNote ? new[] { -5, 0, 4 } : new[] { -7, -3, 0 };
            string[] names = { "tom_low", "tom_mid", "tom_hi" };
            for (int i = 0; i < 3; i++)
                if (!result.ContainsKey(names[i])) result[names[i]] = tom with { Pitch = Clamp(tom.ChannelIndex, tom.Pitch + offs[i]) };
        }
        else if (result.TryGetValue("snare", out var sn))
        {
            string[] names = { "tom_low", "tom_mid", "tom_hi" };
            int[] offs = { -9, -6, -3 };
            for (int i = 0; i < 3; i++)
                if (!result.ContainsKey(names[i])) result[names[i]] = sn with { Pitch = Clamp(sn.ChannelIndex, sn.Pitch + offs[i]) };
        }
        for (int pass = 0; pass < 3; pass++)
            foreach (var kv in Fallback)
                if (!result.ContainsKey(kv.Key) && result.TryGetValue(kv.Value, out var src)) result[kv.Key] = src;
        return result;
    }

    /// <summary>
    /// Build a new song for a console from a MIDI file. Timing: the first tempo sets the bpm and note positions follow the
    /// file's ticks (later tempo changes are not followed); notes are quantised to steps. MIDI channel 10 becomes the
    /// console's drums (General MIDI keys -> kit pieces), the other (track, channel) parts go to the console's channels,
    /// busiest part first, with an instrument chosen from the General MIDI program. A part with more notes at once than
    /// its channel can play keeps its highest notes; notes outside a channel's range are moved by octaves.
    /// </summary>
    public static Song Import(MidiFile f, MidiImportOptions? options, out MidiImportReport report)
    {
        options ??= new MidiImportOptions();
        var con = Consoles.Find(options.ConsoleId ?? Consoles.StudioId) ?? throw new ArgumentException($"Unknown console '{options.ConsoleId}'");
        string kit = (options.Kit ?? "default").Trim().ToLowerInvariant();
        if (kit.Length == 0) kit = "default";
        if (kit is not ("default" or "808" or "909")) throw new ArgumentException($"Unknown kit '{options.Kit}': use \"default\", \"808\" or \"909\"");
        if (options.StepsPerBeat != 0 && (options.StepsPerBeat < 1 || options.StepsPerBeat > 48)) throw new ArgumentException("stepsPerBeat must be 1..48 (or 0 = automatic)");
        var rep = report = new MidiImportReport { Console = con.Id, Format = f.Format, Ppq = f.Ppq, NotesInFile = f.Notes.Count };

        const int maxSteps = 32768, maxNotesPerChannel = 100_000;
        int spb = options.StepsPerBeat > 0 ? options.StepsPerBeat : ChooseStepsPerBeat(f);
        long lastTick = f.Notes.Count == 0 ? 0 : f.Notes.Max(n => n.Tick + Math.Max(0, n.Duration));
        if (options.StepsPerBeat <= 0)
            while (spb > 4 && (double)lastTick * spb / f.Ppq > maxSteps) spb = spb == 6 ? 4 : spb / 2; // a long file: fall back to a coarser grid
        int Step(long tick) => (int)Math.Min(int.MaxValue / 2, Math.Round((double)tick * spb / f.Ppq));

        double bpm = con.DefaultBpm;
        if (f.Tempos.Count > 0)
        {
            bpm = 60_000_000.0 / f.Tempos[0].MicrosPerQuarter;
            if (f.Tempos.Select(t => t.MicrosPerQuarter).Distinct().Count() > 1)
                rep.Warnings.Add($"the file changes tempo {f.Tempos.Count - 1} time(s); the song uses the first tempo ({bpm:0.#} bpm) throughout, so later sections play at a different speed than in the file");
        }
        else rep.Warnings.Add($"the file sets no tempo; using {bpm:0} bpm");
        if (bpm < 20 || bpm > 999) { rep.Warnings.Add($"tempo {bpm:0.#} bpm is outside 20..999 and was clamped"); bpm = Math.Clamp(bpm, 20, 999); }

        var song = con.CreateSong(string.IsNullOrWhiteSpace(options.Name) ? f.TrackNames.FirstOrDefault(n => n.Length > 0) ?? "MIDI import" : options.Name!.Trim());
        song.Bpm = Math.Round(bpm, 2); song.StepsPerBeat = spb; song.Loop = false; song.Script = null;
        foreach (var ch in song.Channels) ch.Notes.Clear();
        bool velocities = con.SupportsSynthFeatures;

        // ---- parts
        var parts = new Dictionary<(int, int), Part>();
        foreach (var n in f.Notes)
        {
            if (options.Tracks != null && !options.Tracks.Contains(n.Track + 1)) continue;
            if (options.Channels != null && !options.Channels.Contains(n.Channel + 1)) continue;
            if (!parts.TryGetValue((n.Track, n.Channel), out var p))
            {
                parts[(n.Track, n.Channel)] = p = new Part { Track = n.Track, Channel = n.Channel };
                p.Report.Track = n.Track + 1;
                p.Report.TrackName = n.Track < f.TrackNames.Count ? f.TrackNames[n.Track] : "";
                p.Report.MidiChannel = n.Channel + 1;
                p.Report.Program = n.Channel == 9 ? null : f.Programs.TryGetValue((n.Track, n.Channel), out int pr) ? pr : 0;
            }
            p.Notes.Add(n);
        }
        foreach (var p in parts.Values) p.Report.Notes = p.Notes.Count;
        var ordered = parts.Values.OrderByDescending(p => p.Notes.Count).ThenBy(p => p.Track).ThenBy(p => p.Channel).ToList();
        rep.Parts = parts.Values.OrderBy(p => p.Track).ThenBy(p => p.Channel).Select(p => p.Report).ToList();
        if (parts.Count == 0) rep.Warnings.Add(f.Notes.Count == 0 ? "the file contains no notes" : "the tracks / channels filter matches no notes");

        var used = new bool[con.Channels.Length];
        var perChannel = new List<Note>[con.Channels.Length];
        for (int i = 0; i < perChannel.Length; i++) perChannel[i] = new List<Note>();
        int beyond = 0;

        // ---- drums (MIDI channel 10)
        var drumParts = ordered.Where(p => p.Channel == 9).ToList();
        if (drumParts.Count > 0)
        {
            var kitMap = BuildKit(song, con, kit);
            if (kitMap.Count == 0)
            {
                foreach (var p in drumParts) { p.Report.Dropped = p.Notes.Count; p.Report.Note = $"console '{con.Id}' has no drum channel"; }
                rep.Warnings.Add($"console '{con.Id}' has no drum channel: the {drumParts.Sum(p => p.Notes.Count)} drum notes of MIDI channel 10 were left out");
            }
            else
            {
                // (step, priority, piece) per console channel; a monophonic drum channel keeps the highest-priority piece of a step
                var hits = new Dictionary<int, List<(int Step, int Prio, KitPiece Piece, int Vel, Part From)>>();
                var unknown = new SortedSet<int>();
                foreach (var p in drumParts)
                    foreach (var n in p.Notes)
                    {
                        string? piece = PieceOfGmNote(n.Pitch);
                        if (piece == null || !kitMap.TryGetValue(piece, out var kp)) { p.Report.Dropped++; unknown.Add(n.Pitch); continue; }
                        int step = Step(n.Tick);
                        if (step >= maxSteps) { p.Report.Dropped++; beyond++; continue; }
                        if (!hits.TryGetValue(kp.ChannelIndex, out var list)) hits[kp.ChannelIndex] = list = new();
                        list.Add((step, Array.IndexOf(Pieces, piece), kp, n.Velocity, p));
                    }
                if (unknown.Count > 0) rep.Warnings.Add($"drum keys without an equivalent on this console were left out: {string.Join(", ", unknown)}");
                foreach (var (ci, list) in hits)
                {
                    used[ci] = true;
                    int poly = Math.Max(1, con.Channels[ci].Polyphony);
                    var sorted = list.OrderBy(h => h.Step).ThenBy(h => h.Prio).ToList();
                    var kept = new List<(int Step, int Prio, KitPiece Piece, int Vel, Part From)>();
                    foreach (var h in sorted)
                    {
                        bool clash = poly == 1 ? kept.Count > 0 && kept[^1].Step == h.Step
                            : kept.Count(k => k.Step == h.Step) >= poly || kept.Any(k => k.Step == h.Step && ReferenceEquals(k.Piece.Inst, h.Piece.Inst) && k.Piece.Pitch == h.Piece.Pitch);
                        if (clash) { h.From.Report.Dropped++; continue; }
                        kept.Add(h);
                    }
                    for (int k = 0; k < kept.Count; k++)
                    {
                        var h = kept[k];
                        int len = poly == 1 && k + 1 < kept.Count ? Math.Max(1, Math.Min(spb, kept[k + 1].Step - h.Step)) : 1;
                        var note = new Note { Step = h.Step, Length = len, Pitch = h.Piece.Pitch, Volume = Math.Clamp((int)Math.Round(h.Vel * 15 / 127.0), 1, 15), Instrument = h.Piece.Inst.Id };
                        if (velocities) note.Velocity = h.Vel;
                        perChannel[ci].Add(note);
                        h.From.Report.Imported++;
                    }
                }
                foreach (var p in drumParts)
                {
                    var names = hits.Keys.OrderBy(i => i).Select(i => con.Channels[i].Name);
                    p.Report.Channel = p.Report.Imported > 0 ? string.Join(" + ", names) : null;
                    p.Report.Instrument = p.Report.Imported > 0 ? (kit == "default" ? "drum kit" : kit + " kit") : null;
                }
            }
        }

        // ---- melodic parts: busiest first
        foreach (var p in ordered.Where(p => p.Channel != 9))
        {
            int program = p.Report.Program ?? 0, family = program / 8;
            var sortedPitches = p.Notes.Select(n => n.Pitch).OrderBy(x => x).ToList();
            int median = sortedPitches[sortedPitches.Count / 2];
            if (family != 4 && median < 43) family = 4; // very low parts are bass lines whatever the program says

            int target = -1;
            Instrument? inst = null;
            bool Try(int ci)
            {
                if (ci < 0 || ci >= con.Channels.Length || used[ci]) return false;
                var i = InstrumentFor(song, con.Channels[ci], family == 4 && program / 8 != 4 ? 33 : program);
                if (i == null) return false;
                target = ci; inst = i;
                return true;
            }
            // a file this studio exported: track names are channel names
            int byName = Array.FindIndex(con.Channels, s => s.Name.Equals(p.Report.TrackName, StringComparison.OrdinalIgnoreCase));
            bool placed = byName >= 0 && !IsDrumRole(con.Channels[byName]) && Try(byName);
            if (!placed)
                foreach (string role in FamilyRoles[family])
                {
                    for (int ci = 0; ci < con.Channels.Length && !placed; ci++)
                        if (con.Channels[ci].Role.Equals(role, StringComparison.OrdinalIgnoreCase)) placed = Try(ci);
                    if (placed) break;
                }
            for (int ci = 0; ci < con.Channels.Length && !placed; ci++)
                if (!IsDrumRole(con.Channels[ci])) placed = Try(ci);
            for (int ci = 0; ci < con.Channels.Length && !placed; ci++) placed = Try(ci);
            if (!placed)
            {
                p.Report.Dropped = p.Notes.Count;
                p.Report.Note = "no free channel";
                continue;
            }
            used[target] = true;
            var spec = con.Channels[target];
            song.Channels[target].Instrument = inst!.Id;
            p.Report.Channel = spec.Name;
            p.Report.Instrument = inst.Name;

            // octave shift for the whole part, then fold the stragglers
            int bestK = 0, bestOut = int.MaxValue;
            foreach (int k in new[] { 0, -1, 1, -2, 2, -3, 3, -4, 4 })
            {
                int outside = sortedPitches.Count(x => x + 12 * k < spec.MinNote || x + 12 * k > spec.MaxNote);
                if (outside < bestOut) { bestOut = outside; bestK = k; }
            }
            int poly = Math.Max(1, spec.Polyphony);
            var byStep = new SortedDictionary<int, List<Note>>();
            foreach (var n in p.Notes)
            {
                int step = Step(n.Tick);
                if (step >= maxSteps) { p.Report.Dropped++; beyond++; continue; }
                int len = Math.Max(1, Step(n.Tick + Math.Max(0, n.Duration)) - step);
                int pitch = n.Pitch + 12 * bestK;
                if (spec.MaxNote - spec.MinNote >= 11)
                {
                    while (pitch < spec.MinNote) pitch += 12;
                    while (pitch > spec.MaxNote) pitch -= 12;
                }
                pitch = Math.Clamp(pitch, spec.MinNote, spec.MaxNote);
                if (pitch != n.Pitch) p.Report.Shifted++;
                var note = new Note { Step = step, Length = Math.Min(len, maxSteps - step), Pitch = pitch, Volume = Math.Clamp((int)Math.Round(n.Velocity * 15 / 127.0), 1, 15) };
                if (velocities) note.Velocity = n.Velocity;
                if (!byStep.TryGetValue(step, out var at)) byStep[step] = at = new List<Note>();
                if (at.Any(x => x.Pitch == pitch)) { p.Report.Dropped++; continue; }
                at.Add(note);
            }
            var result = perChannel[target];
            var steps = byStep.Keys.ToList();
            var lastOfPitch = new Dictionary<int, Note>();
            for (int si = 0; si < steps.Count; si++)
            {
                var at = byStep[steps[si]].OrderByDescending(x => x.Pitch).ToList();
                if (at.Count > poly) { p.Report.Dropped += at.Count - poly; at = at.Take(poly).ToList(); }
                foreach (var note in at)
                {
                    if (poly == 1)
                    {
                        if (si + 1 < steps.Count) note.Length = Math.Max(1, Math.Min(note.Length, steps[si + 1] - note.Step));
                    }
                    else
                    {
                        if (lastOfPitch.TryGetValue(note.Pitch, out var prev) && prev.End > note.Step) prev.Length = Math.Max(1, note.Step - prev.Step);
                        lastOfPitch[note.Pitch] = note;
                    }
                    result.Add(note);
                    p.Report.Imported++;
                }
            }
            if (poly == 1 && p.Report.Dropped > 0) p.Report.Note = "monophonic channel: only the top line was kept";
        }

        int skipped = rep.Parts.Count(x => x.Channel == null);
        if (skipped > 0)
            rep.Warnings.Add($"{skipped} of {rep.Parts.Count} parts did not fit on console '{con.Id}' ({con.Channels.Length} channels) and were left out: " +
                             string.Join(", ", rep.Parts.Where(x => x.Channel == null).Take(8).Select(x => $"track {x.Track}{(x.TrackName.Length > 0 ? $" '{x.TrackName}'" : "")} ch {x.MidiChannel} ({x.Notes} notes)")));
        if (beyond > 0) rep.Warnings.Add($"{beyond} notes lie beyond the longest song the studio holds ({maxSteps} steps) and were left out");

        int last = 0;
        for (int ci = 0; ci < perChannel.Length; ci++)
        {
            var list = perChannel[ci];
            list.Sort((a, b) => a.Step != b.Step ? a.Step.CompareTo(b.Step) : a.Pitch.CompareTo(b.Pitch));
            if (list.Count > maxNotesPerChannel)
            {
                rep.Warnings.Add($"channel '{con.Channels[ci].Name}' got {list.Count} notes; only the first {maxNotesPerChannel} were kept");
                list.RemoveRange(maxNotesPerChannel, list.Count - maxNotesPerChannel);
            }
            foreach (var n in list) last = Math.Max(last, n.End);
            song.Channels[ci].Notes.AddRange(list);
        }
        int bar = spb * 4;
        if (f.TimeSignature is { } ts && spb * 4 * ts.Numerator % ts.Denominator == 0) bar = Math.Max(1, spb * 4 * ts.Numerator / ts.Denominator);
        song.LengthSteps = Math.Clamp((Math.Max(1, last) + bar - 1) / bar * bar, bar, maxSteps);
        if (con.HasEcho) song.EchoEnabled = false;

        rep.Bpm = song.Bpm; rep.StepsPerBeat = spb; rep.LengthSteps = song.LengthSteps;
        rep.NotesImported = rep.Parts.Sum(x => x.Imported);
        rep.NotesDropped = rep.Parts.Sum(x => x.Dropped);
        rep.NotesShifted = rep.Parts.Sum(x => x.Shifted);
        return song;
    }
}
