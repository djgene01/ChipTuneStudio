namespace ChipTuneStudio.Core;

/// <summary>
/// Adding and removing tracks on the free-form studio console, and the per-track voice count. The classic consoles keep
/// the channels of their chip: every operation here refuses them with a message that says so.
/// </summary>
public static class TrackOps
{
    static void RequireFlexible(ConsoleTemplate con, string what)
    {
        if (!con.FlexibleChannels)
            throw new ArgumentException($"{what} only works on the studio console: '{con.Id}' has the {con.Channels.Length} fixed channels of its sound chip");
    }

    /// <summary>True if the channel is a track added to the song (not one of the console's own channels).</summary>
    public static bool IsExtra(ConsoleTemplate con, int index) => index >= con.Channels.Length;

    /// <summary>A name no channel of the song has yet ("Track 13", "Strings 2", ...).</summary>
    public static string UniqueName(Song song, string? wanted)
    {
        string label = string.IsNullOrWhiteSpace(wanted) ? $"Track {song.Channels.Count + 1}" : wanted.Trim();
        if (label.Length > 32) label = label[..32].TrimEnd();
        string name = label;
        for (int k = 2; song.Channels.Any(c => c != null && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)); k++) name = $"{label} {k}";
        return name;
    }

    /// <summary>Append a track to a studio song. Returns its index.</summary>
    /// <param name="role">"lead", "pad", "bass", "drums", ... (free text; "drums" / "perc" make it a drum track for the kit tools).</param>
    public static int Add(Song song, ConsoleTemplate con, string? name = null, int? instrumentId = null, string? role = null, int? polyphony = null)
    {
        RequireFlexible(con, "Adding a track");
        if (song.Channels.Count >= con.MaxChannels)
            throw new ArgumentException($"The song already has {song.Channels.Count} tracks; the studio console plays at most {con.MaxChannels}");
        if (polyphony is int p && (p < 1 || p > ConsoleTemplate.MaxPolyphony)) throw new ArgumentException($"polyphony must be 1..{ConsoleTemplate.MaxPolyphony}");
        if (instrumentId is int id && song.FindInstrument(id) == null) throw new ArgumentException($"No instrument with id {id}");
        string r = string.IsNullOrWhiteSpace(role) ? "" : role.Trim().ToLowerInvariant();
        var template = con.Channels.Length > 0 ? con.Channels[0] : null;
        int inst = instrumentId
                   ?? song.FindInstrument(r.StartsWith("drum") || r.StartsWith("perc") ? "Kick" : template?.DefaultInstrument ?? "")?.Id
                   ?? song.Instruments.FirstOrDefault()?.Id ?? 1;
        song.Channels.Add(new Channel { Name = UniqueName(song, name), Instrument = inst, Role = r.Length == 0 ? null : r, Polyphony = polyphony });
        return song.Channels.Count - 1;
    }

    /// <summary>Remove an added track (the console's own channels cannot be removed). Sidechain sources that pointed at later tracks follow them.</summary>
    public static Channel Remove(Song song, ConsoleTemplate con, int index)
    {
        RequireFlexible(con, "Removing a track");
        if (index < 0 || index >= song.Channels.Count) throw new ArgumentException($"Channel index {index} out of range 0..{song.Channels.Count - 1}");
        if (!IsExtra(con, index))
            throw new ArgumentException($"'{song.Channels[index].Name}' is one of the console's own {con.Channels.Length} channels and cannot be removed (only added tracks can); clear or mute it instead");
        var gone = song.Channels[index];
        song.Channels.RemoveAt(index);
        foreach (var ch in song.Channels)
            if (ch?.Duck is { } d)
            {
                if (d.Source == index) ch.Duck = null;
                else if (d.Source > index) d.Source--;
            }
        return gone;
    }

    /// <summary>Set how many notes a studio track plays at once (null = the console's usual 8). Existing notes are kept; more than this at once are voice-stolen when played.</summary>
    public static void SetPolyphony(Song song, ConsoleTemplate con, int index, int? polyphony)
    {
        RequireFlexible(con, "Changing a track's voices");
        if (index < 0 || index >= song.Channels.Count) throw new ArgumentException($"Channel index {index} out of range 0..{song.Channels.Count - 1}");
        if (polyphony is int p && (p < 1 || p > ConsoleTemplate.MaxPolyphony)) throw new ArgumentException($"polyphony must be 1..{ConsoleTemplate.MaxPolyphony} (or null for the console's usual {con.SpecOf(null, index).Polyphony})");
        int usual = (index < con.Channels.Length ? con.Channels[index] : con.Channels[0]).Polyphony;
        song.Channels[index].Polyphony = polyphony == usual ? null : polyphony;
    }
}
