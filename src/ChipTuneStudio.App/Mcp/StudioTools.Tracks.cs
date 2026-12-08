using System.Text.Json.Nodes;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App.Mcp;

// Tracks of the studio console: add_channel / remove_channel (the classic consoles keep the channels of their chip).
public sealed partial class StudioTools
{
    object AddChannel(JsonObject a)
    {
        int? polyphony = Int(a, "polyphony");
        int index = TrackOps.Add(Song, Con, Str(a, "name"), InstrumentId(a["instrument"]), Str(a, "role"), polyphony);
        var ch = Song.Channels[index];
        if (Num(a, "pan") is { } pan) ch.Pan = Math.Clamp(pan, -1, 1);
        if (Num(a, "volume") is { } vol) ch.Volume = Math.Clamp(vol, 0, 8);
        _w.SongEdited("Claude: add track " + ch.Name);
        return new
        {
            added = ch.Name, index, role = Spec(index)?.Role, polyphony = Poly(index), instrument = Song.FindInstrument(ch.Instrument)?.ToString(),
            channels = Song.Channels.Count, maxChannels = Con.MaxChannels,
        };
    }

    object RemoveChannel(JsonObject a)
    {
        int index = ChannelIndex(a);
        int notes = Song.Channels[index].Notes.Count;
        var gone = TrackOps.Remove(Song, Con, index);
        _w.TrackRemoved(index);
        _w.SongEdited("Claude: remove track " + gone.Name);
        return new { removed = gone.Name, notesRemoved = notes, channels = Song.Channels.Count, note = "Channel indices after the removed track moved down by one; undo (Ctrl+Z in the app) brings it back." };
    }

    void RegisterTracks()
    {
        Add("add_channel",
            "Studio console only: add a track to the song (it starts with 12; up to 32). Every track plays every instrument. " +
            "name (default \"Track N\"; made unique), instrument (id or name; default the console's first lead, or Kick for a drum track), " +
            "role (free text shown in get_song - lead, pad, bass, keys, drums, perc ...; \"drums\" or \"perc\" makes it a drum track for the drum grid and kits), " +
            "polyphony = notes it can play at once, 1..32 (default 8), pan (-1..1), volume. Returns the new channel index. " +
            "The classic consoles have the fixed channels of their sound chip: there this tool returns an error.",
            Schema("\"name\":{\"type\":\"string\"},\"instrument\":{\"type\":[\"integer\",\"string\"],\"description\":\"Instrument id or name\"}," +
                   "\"role\":{\"type\":\"string\",\"description\":\"lead, pad, bass, keys, drums, perc ...\"}," +
                   "\"polyphony\":{\"type\":\"integer\",\"description\":\"Notes at once, 1..32 (default 8)\"}," +
                   "\"pan\":{\"type\":\"number\"},\"volume\":{\"type\":\"number\"}"),
            AddChannel);

        Add("remove_channel",
            "Studio console only: remove a track that was added to the song (by add_channel, a MIDI import or a script), with its notes. " +
            "The console's own 12 channels cannot be removed - clear or mute those instead. Later channels move down one index. Undoable in the app.",
            Schema(ChannelProp, "channel"),
            RemoveChannel);
    }
}
