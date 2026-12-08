namespace ChipTuneStudio.Core;

// Hand-arranging helpers without any UI: the drum-grid model (rows of drum sounds <-> ordinary notes of a channel),
// bar operations across all channels (insert / delete / duplicate / copy ranges, with the automation lanes), channel
// range copy, transposition and the playback-only solo filter.

/// <summary>One row of the drum grid: a drum sound = an instrument played at one pitch.</summary>
/// <param name="Piece">Kit piece ("kick", "snare" ...) or null for a sound that is not a standard kit piece.</param>
/// <param name="Extra">True for a row that is not part of the kit (added by hand, or found in the channel's notes).</param>
public sealed record DrumRow(string Name, int InstrumentId, int Pitch, string? Piece, bool Extra = false);

public static class DrumGridModel
{
    /// <summary>Kits of the studio console: the classic sampled / chip drums and the two drum machines.</summary>
    public static readonly string[] Kits = { "default", "808", "909" };

    // rows are listed top to bottom; the kick sits at the bottom like on a drum map
    static readonly string[] Order = { "clave", "cowbell", "shaker", "ride", "crash", "tom_hi", "tom_mid", "tom_low", "tom", "open_hat", "hat", "rim", "clap", "snare", "kick" };

    public static bool IsDrum(Instrument? i) => i != null && (i.DefaultNote != null || i.Drum != null);

    /// <summary>"808" / "909" for the drum-machine instruments, "default" for everything else.</summary>
    public static string KitOf(Instrument i) =>
        i.Name.StartsWith("808 ", StringComparison.Ordinal) ? "808" : i.Name.StartsWith("909 ", StringComparison.Ordinal) ? "909" : "default";

    static int Clamp(ChannelSpec spec, int pitch) => Math.Clamp(pitch, spec.MinNote, Math.Max(spec.MinNote, spec.MaxNote));

    /// <summary>The row a drum instrument gets on a channel (its default note, brought into the channel's range).</summary>
    public static DrumRow RowFor(Instrument i, ChannelSpec spec, bool extra = false) =>
        new(i.Name, i.Id, Clamp(spec, i.DefaultNote ?? 60), Midi.PieceOf(i), extra);

    /// <summary>Drum instruments of the song that a channel of this kind can play.</summary>
    public static List<Instrument> Candidates(Song song, ChannelSpec spec) =>
        song.Instruments.Where(i => i != null && IsDrum(i) && Midi.KindOk(i.For, spec.Kind)).ToList();

    /// <summary>True if the song has instruments of more than one kit for this channel (the kit picker is useful).</summary>
    public static bool HasKits(Song song, ChannelSpec spec) => Candidates(song, spec).Select(KitOf).Distinct().Count() > 1;

    /// <summary>The kit most of the channel's drum notes use ("default" when there are none).</summary>
    public static string DetectKit(Song song, int channel)
    {
        var ch = song.Channels[channel];
        var byId = song.Instruments.Where(i => i != null).GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        var count = new Dictionary<string, int>();
        foreach (var n in ch.Notes)
            if (byId.TryGetValue(n.Instrument ?? ch.Instrument, out var ins) && IsDrum(ins))
                count[KitOf(ins)] = count.GetValueOrDefault(KitOf(ins)) + 1;
        return count.Count == 0 ? "default" : count.OrderByDescending(kv => kv.Value).ThenBy(kv => Array.IndexOf(Kits, kv.Key)).First().Key;
    }

    /// <summary>
    /// Rows of the grid for one channel, top to bottom: the kit's pieces (one instrument per piece), then the rows
    /// added by hand, then one row for every (instrument, pitch) that occurs in the channel's notes but has no row yet -
    /// so no note of the channel is ever hidden.
    /// </summary>
    public static List<DrumRow> Rows(Song song, ConsoleTemplate con, int channel, string kit, IEnumerable<DrumRow>? extra = null)
    {
        var rows = new List<DrumRow>();
        if (channel < 0 || channel >= con.ChannelCount(song)) return rows;
        var spec = con.SpecOf(song, channel);
        var ch = song.Channels[channel];
        var cands = Candidates(song, spec);
        if (cands.Select(KitOf).Distinct().Count() > 1)
        {
            var ofKit = cands.Where(i => KitOf(i) == kit).ToList();
            if (ofKit.Count > 0) cands = ofKit;
        }
        bool namedToms = cands.Any(i => Midi.PieceOf(i) is "tom_low" or "tom_mid" or "tom_hi");
        foreach (string piece in Order)
        {
            if (piece == "tom" && namedToms) continue; // a generic tom only where the kit has no low / mid / hi toms
            var hit = cands.Where(i => Midi.PieceOf(i) == piece)
                .OrderBy(i => i.Name.Replace(" ", "").Replace("808", "").Replace("909", "").Equals(piece.Replace("_", ""), StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .FirstOrDefault();
            if (hit != null) rows.Add(RowFor(hit, spec));
        }
        bool Has(int id, int pitch) => rows.Any(r => r.InstrumentId == id && r.Pitch == pitch);
        if (extra != null)
            foreach (var r in extra)
                if (!Has(r.InstrumentId, r.Pitch) && song.FindInstrument(r.InstrumentId) != null) rows.Add(r with { Extra = true });
        foreach (var n in ch.Notes.OrderByDescending(n => n.Pitch))
        {
            int id = n.Instrument ?? ch.Instrument;
            if (Has(id, n.Pitch)) continue;
            var ins = song.FindInstrument(id);
            string name = ins == null ? $"#{id}" : ins.Name;
            if (ins == null || n.Pitch != Clamp(spec, ins.DefaultNote ?? n.Pitch) || !IsDrum(ins)) name += " " + Music.NoteName(n.Pitch);
            rows.Add(new DrumRow(name, id, n.Pitch, ins == null ? null : Midi.PieceOf(ins), true));
        }
        return rows;
    }

    public static bool Matches(Channel ch, DrumRow row, Note n) => n.Pitch == row.Pitch && (n.Instrument ?? ch.Instrument) == row.InstrumentId;

    /// <summary>The hit of a row that starts on a step (null = empty cell).</summary>
    public static Note? Find(Channel ch, DrumRow row, int step) => ch.Notes.FirstOrDefault(n => n.Step == step && Matches(ch, row, n));

    /// <summary>A note of another row that starts on this step (on a one-note-at-a-time channel it owns the step).</summary>
    public static Note? Other(Channel ch, DrumRow row, int step) => ch.Notes.FirstOrDefault(n => n.Step == step && !Matches(ch, row, n));

    /// <summary>Length in steps a new hit gets: cymbals ring, everything else is one step.</summary>
    public static int HitLength(DrumRow row) => row.Piece switch { "crash" => 4, "open_hat" or "ride" => 2, _ => 1 };

    /// <summary>
    /// Set one cell: volume 1..15 writes (or updates) a hit, 0 clears it. On a one-note-at-a-time channel a new hit
    /// replaces whatever else starts on, or still sounds at, that step. Returns true if the channel changed.
    /// </summary>
    public static bool Set(Channel ch, DrumRow row, int step, int volume, int polyphony)
    {
        if (step < 0) return false;
        var have = Find(ch, row, step);
        if (volume <= 0)
        {
            if (have == null) return false;
            ch.Notes.Remove(have);
            return true;
        }
        volume = Math.Clamp(volume, 1, 15);
        if (have != null)
        {
            if (have.Volume == volume) return false;
            have.Volume = volume;
            return true;
        }
        ch.Place(new Note { Step = step, Length = HitLength(row), Pitch = row.Pitch, Volume = volume, Instrument = row.InstrumentId }, polyphony);
        return true;
    }

    /// <summary>Remove every hit of a row that starts in [from, to). Returns how many.</summary>
    public static int ClearRow(Channel ch, DrumRow row, int from = 0, int to = int.MaxValue) =>
        ch.Notes.RemoveAll(n => n.Step >= from && n.Step < to && Matches(ch, row, n));

    /// <summary>Move every hit of the kit's pieces to the same piece of another kit (rows without a counterpart stay). Returns how many notes changed.</summary>
    public static int SwapKit(Song song, ConsoleTemplate con, int channel, string toKit)
    {
        var ch = song.Channels[channel];
        var target = Rows(song, con, channel, toKit).Where(r => !r.Extra && r.Piece != null).GroupBy(r => r.Piece!).ToDictionary(g => g.Key, g => g.First());
        var byId = song.Instruments.Where(i => i != null).GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        int changed = 0;
        foreach (var n in ch.Notes)
        {
            if (!byId.TryGetValue(n.Instrument ?? ch.Instrument, out var ins) || !IsDrum(ins)) continue;
            string? piece = Midi.PieceOf(ins);
            if (piece == null || !target.TryGetValue(piece, out var row)) continue;
            if (row.InstrumentId == ins.Id && row.Pitch == n.Pitch) continue;
            n.Instrument = row.InstrumentId; n.Pitch = row.Pitch;
            changed++;
        }
        if (changed > 0) ch.Notes.Sort((a, b) => a.Step != b.Step ? a.Step.CompareTo(b.Step) : a.Pitch.CompareTo(b.Pitch));
        return changed;
    }
}

/// <summary>Notes (and automation points) of a step range of every channel, relative to the range start.</summary>
public sealed class SongClip
{
    public int Length { get; init; }
    public List<List<Note>> Channels { get; init; } = new();
    public int NoteCount => Channels.Sum(c => c.Count);
}

public static class BarOps
{
    static IEnumerable<List<AutomationLane>> Lanes(Song s)
    {
        if (s.Automation != null) yield return s.Automation;
        foreach (var ch in s.Channels) if (ch?.Automation != null) yield return ch.Automation;
    }

    /// <summary>Insert empty steps at a position: everything from there on moves right. Returns the steps actually inserted.</summary>
    public static int Insert(Song s, int at, int count, int maxSteps)
    {
        at = Math.Clamp(at, 0, s.LengthSteps);
        count = Math.Min(count, maxSteps - s.LengthSteps);
        if (count <= 0) return 0;
        foreach (var ch in s.Channels)
            foreach (var n in ch.Notes)
                if (n.Step >= at) n.Step += count;
        foreach (var lanes in Lanes(s))
            foreach (var l in lanes)
                if (l?.Points != null)
                    foreach (var p in l.Points)
                        if (p != null && p.Step >= at) p.Step += count;
        s.LengthSteps += count;
        return count;
    }

    /// <summary>
    /// Cut the steps [from, to) out of the song: notes that start there are removed, notes reaching into the range are
    /// shortened, everything after it moves left. The song keeps at least <paramref name="minLength"/> steps.
    /// Returns the number of notes removed.
    /// </summary>
    public static int Delete(Song s, int from, int to, int minLength = 1)
    {
        from = Math.Clamp(from, 0, s.LengthSteps); to = Math.Clamp(to, from, s.LengthSteps);
        int count = to - from, removed = 0;
        if (count <= 0) return 0;
        foreach (var ch in s.Channels)
        {
            removed += ch.Notes.RemoveAll(n => n.Step >= from && n.Step < to);
            foreach (var n in ch.Notes)
            {
                if (n.Step >= to) n.Step -= count;
                else if (n.End > from) n.Length = Math.Max(1, from - n.Step);
            }
        }
        foreach (var lanes in Lanes(s))
            foreach (var l in lanes)
            {
                if (l?.Points == null) continue;
                l.Points.RemoveAll(p => p != null && p.Step >= from && p.Step < to);
                foreach (var p in l.Points)
                    if (p != null && p.Step >= to) p.Step -= count;
            }
        s.LengthSteps = Math.Max(Math.Max(1, minLength), s.LengthSteps - count);
        return removed;
    }

    /// <summary>The notes of [from, to) of every channel (notes are cut at the range end).</summary>
    public static SongClip Copy(Song s, int from, int to)
    {
        from = Math.Max(0, from); to = Math.Max(from, to);
        var clip = new SongClip { Length = to - from };
        foreach (var ch in s.Channels)
            clip.Channels.Add(ch.Notes.Where(n => n.Step >= from && n.Step < to).Select(n =>
            {
                var c = NoteEdit.Clone(n);
                c.Step -= from;
                c.Length = Math.Max(1, Math.Min(c.Length, to - n.Step));
                return c;
            }).ToList());
        return clip;
    }

    /// <summary>
    /// Put a clip back at a step, channel for channel, replacing what is in that range (insert = false) or pushing the
    /// rest of the song right first (insert = true). The song grows if needed. Returns the notes written.
    /// </summary>
    public static int Paste(Song s, SongClip clip, int at, bool insert, int maxSteps)
    {
        if (clip.Length <= 0 || at < 0 || at >= maxSteps) return 0;
        if (insert && Insert(s, at, clip.Length, maxSteps) < clip.Length) return 0;
        int end = Math.Min(maxSteps, at + clip.Length), written = 0;
        for (int c = 0; c < s.Channels.Count && c < clip.Channels.Count; c++)
        {
            var ch = s.Channels[c];
            if (!insert)
            {
                ch.Notes.RemoveAll(n => n.Step >= at && n.Step < end);
                foreach (var n in ch.Notes)
                    if (n.Step < at && n.End > at) n.Length = at - n.Step;
            }
            foreach (var src in clip.Channels[c])
            {
                if (at + src.Step >= end) continue;
                var n = NoteEdit.Clone(src);
                n.Step = at + src.Step;
                n.Length = Math.Max(1, Math.Min(n.Length, end - n.Step));
                ch.Notes.Add(n);
                written++;
            }
            ch.Notes.Sort((a, b) => a.Step != b.Step ? a.Step.CompareTo(b.Step) : a.Pitch.CompareTo(b.Pitch));
        }
        if (end > s.LengthSteps) s.LengthSteps = end;
        return written;
    }

    /// <summary>Repeat [from, to) right after itself (the rest of the song moves right). Returns the notes written, -1 if the song would get too long.</summary>
    public static int Duplicate(Song s, int from, int to, int maxSteps)
    {
        from = Math.Clamp(from, 0, s.LengthSteps); to = Math.Clamp(to, from, s.LengthSteps);
        if (to <= from) return 0;
        if (s.LengthSteps + (to - from) > maxSteps) return -1;
        var clip = Copy(s, from, to);
        // automation of the range is repeated as well
        var points = Lanes(s).SelectMany(l => l).Where(l => l?.Points != null)
            .Select(l => (lane: l, pts: l.Points.Where(p => p != null && p.Step >= from && p.Step < to).Select(p => new AutomationPoint { Step = p.Step + (to - from), Value = p.Value }).ToList())).ToList();
        int n = Paste(s, clip, to, true, maxSteps);
        foreach (var (lane, pts) in points)
        {
            lane.Points.AddRange(pts);
            lane.Points.Sort((a, b) => a.Step.CompareTo(b.Step));
        }
        return n;
    }

    /// <summary>End of the last note, rounded up to whole bars (at least one bar).</summary>
    public static int LengthOfNotes(Song s, int barSteps)
    {
        barSteps = Math.Max(1, barSteps);
        int last = s.Channels.SelectMany(c => c.Notes).Select(n => n.End).DefaultIfEmpty(0).Max();
        return Math.Max(barSteps, (last + barSteps - 1) / barSteps * barSteps);
    }

    /// <summary>
    /// Copy the notes of [from, to) of one channel onto another (same position). Per-note instruments the target
    /// cannot play are dropped back to the target channel's instrument.
    /// </summary>
    public static EditReport CopyChannel(Song s, ConsoleTemplate con, int source, int target, int from, int to, int maxSteps)
    {
        var clip = NoteEdit.Clone(s.Channels[source].Notes.Where(n => n.Step >= from && n.Step < to));
        if (clip.Count == 0 || source == target) return new EditReport(0, 0, 0, 0);
        var spec = con.SpecOf(s, target);
        foreach (var n in clip)
            if (n.Instrument is int id && (s.FindInstrument(id) is not { } ins || !Midi.KindOk(ins.For, spec.Kind))) n.Instrument = null;
        NoteEdit.Paste(s.Channels[target], clip, clip.Min(n => n.Step), spec.MinNote, spec.MaxNote, Math.Max(1, spec.Polyphony), maxSteps, out var report);
        return report;
    }

    /// <summary>Transpose notes by semitones; a note that would leave [min, max] is folded back by octaves. Returns how many were folded.</summary>
    public static int Transpose(IEnumerable<Note> notes, int semitones, int min, int max)
    {
        int folded = 0;
        foreach (var n in notes)
        {
            int want = n.Pitch + semitones, p = NoteEdit.FoldPitch(want, min, max);
            if (p != want) folded++;
            n.Pitch = p;
        }
        return folded;
    }

    /// <summary>Playback-only solo: mute every channel that is not soloed (call on a copy of the song, never on the project).</summary>
    public static void ApplySolo(Song copy, IReadOnlyCollection<int> solo)
    {
        if (solo.Count == 0) return;
        for (int c = 0; c < copy.Channels.Count; c++)
            if (!solo.Contains(c)) copy.Channels[c].Muted = true;
    }
}
