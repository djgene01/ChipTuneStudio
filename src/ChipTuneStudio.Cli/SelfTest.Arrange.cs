using ChipTuneStudio.Core;

namespace ChipTuneStudio.Cli;

// Checks of the drum-grid model, the bar operations and the solo filter (Core/Arrange.cs).
static partial class SelfTest
{
    static void Arrange()
    {
        const int max = 100000;
        var studio = Consoles.Get(Consoles.StudioId);
        var s = studio.CreateSong("arr");
        s.LengthSteps = 64;
        int drums = Array.FindIndex(studio.Channels, c => c.Name == "Drums");

        // ---- rows and kits
        var def = DrumGridModel.Rows(s, studio, drums, "default");
        var r808 = DrumGridModel.Rows(s, studio, drums, "808");
        var r909 = DrumGridModel.Rows(s, studio, drums, "909");
        Check(def.Count >= 10 && def[^1].Name == "Kick" && def.All(r => !r.Name.StartsWith("808") && !r.Name.StartsWith("909")), $"arrange: default kit has {def.Count} rows, kick at the bottom");
        Check(r808.All(r => r.Name.StartsWith("808 ")) && r808.Any(r => r.Piece == "cowbell") && r808[^1].Name == "808 Kick", $"arrange: 808 kit rows ({r808.Count}) incl. cowbell");
        Check(r909.All(r => r.Name.StartsWith("909 ")) && r909.Any(r => r.Piece == "ride") && r909.All(r => r.Piece != "cowbell"), $"arrange: 909 kit rows ({r909.Count}) incl. ride, no cowbell");
        Check(DrumGridModel.HasKits(s, studio.Channels[drums]) && r808.Select(r => (r.InstrumentId, r.Pitch)).Distinct().Count() == r808.Count, "arrange: kit rows are distinct");

        // ---- cells <-> ordinary notes
        var ch = s.Channels[drums];
        var kick = r808[^1]; var hat = r808.First(r => r.Piece == "hat"); var snare = r808.First(r => r.Piece == "snare");
        bool a = DrumGridModel.Set(ch, kick, 0, 12, 8), b = DrumGridModel.Set(ch, hat, 0, 12, 8), c2 = DrumGridModel.Set(ch, snare, 4, 15, 8);
        Check(a && b && c2 && ch.Notes.Count == 3 && ch.Notes.All(n => n.Instrument != null), "arrange: grid hits are ordinary notes with an instrument");
        Check(DrumGridModel.Find(ch, kick, 0) is { Volume: 12 } && DrumGridModel.Find(ch, hat, 0) != null && DrumGridModel.Find(ch, kick, 4) == null, "arrange: hits on one step of a polyphonic track coexist");
        Check(DrumGridModel.Set(ch, kick, 0, 15, 8) && DrumGridModel.Find(ch, kick, 0)!.Volume == 15 && !DrumGridModel.Set(ch, kick, 0, 15, 8), "arrange: setting a cell again changes the accent only");
        Check(DrumGridModel.Set(ch, kick, 0, 0, 8) && ch.Notes.Count == 2 && !DrumGridModel.Set(ch, kick, 0, 0, 8), "arrange: volume 0 clears a cell");
        Check(DrumGridModel.DetectKit(s, drums) == "808", "arrange: the kit is detected from the notes");
        int swapped = DrumGridModel.SwapKit(s, studio, drums, "909");
        Check(swapped == 2 && DrumGridModel.DetectKit(s, drums) == "909" && DrumGridModel.Rows(s, studio, drums, "909").All(r => !r.Extra), $"arrange: swapping the kit moves {swapped} hits to the 909 pieces");

        // a note that matches no row gets its own row
        ch.Notes.Add(new Note { Step = 8, Length = 2, Pitch = 72, Volume = 10, Instrument = s.FindInstrument("Square Lead")!.Id });
        var withOther = DrumGridModel.Rows(s, studio, drums, "909");
        Check(withOther.Count(r => r.Extra) == 1 && withOther.First(r => r.Extra).Name.Contains("Square Lead") && ch.Notes.All(n => withOther.Any(r => DrumGridModel.Matches(ch, r, n))),
            "arrange: notes outside the kit get an extra row (nothing is hidden)");
        Check(DrumGridModel.ClearRow(ch, withOther.First(r => r.Extra)) == 1, "arrange: clear row");

        // ---- mono console: one hit per step
        var nes = Consoles.Get("nes");
        var ns = nes.CreateSong("n");
        int noise = Array.FindIndex(nes.Channels, x => x.Kind == "noise"), dpcm = Array.FindIndex(nes.Channels, x => x.Kind == "dpcm");
        var nrows = DrumGridModel.Rows(ns, nes, noise, "default");
        var drows = DrumGridModel.Rows(ns, nes, dpcm, "default");
        Check(nrows.Count >= 2 && drows.Count >= 2 && nrows.All(r => Midi.KindOk(ns.FindInstrument(r.InstrumentId)!.For, "noise")), $"arrange: nes noise has {nrows.Count} drum rows, dpcm {drows.Count}");
        var nch = ns.Channels[noise];
        DrumGridModel.Set(nch, nrows[0], 0, 12, 1);
        DrumGridModel.Set(nch, nrows[1], 0, 12, 1);
        Check(nch.Notes.Count == 1 && DrumGridModel.Find(nch, nrows[1], 0) != null && DrumGridModel.Other(nch, nrows[0], 0) != null, "arrange: on a one-voice channel a new hit replaces the hit on that step");
        bool allConsoles = true;
        foreach (var con in Consoles.All)
            for (int i = 0; i < con.Channels.Length; i++)
            {
                var song = ExampleSongs.Create(con);
                var rows = DrumGridModel.Rows(song, con, i, DrumGridModel.DetectKit(song, i));
                if (!song.Channels[i].Notes.All(n => rows.Any(r => DrumGridModel.Matches(song.Channels[i], r, n)))) allConsoles = false;
            }
        Check(allConsoles, "arrange: every note of every example channel has a grid row on all consoles");

        // ---- bar operations
        var t = studio.CreateSong("bars");
        t.LengthSteps = 64;
        for (int i = 0; i < 4; i++) t.Channels[0].Notes.Add(new Note { Step = i * 16, Length = 4, Pitch = 60 + i, Volume = 12 });
        t.Channels[1].Notes.Add(new Note { Step = 14, Length = 8, Pitch = 48, Volume = 12 });   // reaches from bar 1 into bar 2
        t.Channels[0].Automation = new List<AutomationLane> { new() { Param = "volume", Points = { new() { Step = 0, Value = 1 }, new() { Step = 20, Value = 0.5 }, new() { Step = 40, Value = 1 } } } };
        Check(BarOps.Insert(t, 16, 16, max) == 16 && t.LengthSteps == 80 && t.Channels[0].Notes.Select(n => n.Step).SequenceEqual(new[] { 0, 32, 48, 64 }) && t.Channels[1].Notes[0].Step == 14
              && t.Channels[0].Automation[0].Points.Select(p => p.Step).SequenceEqual(new[] { 0.0, 36, 56 }), "arrange: insert a bar moves later notes and automation");
        int removed = BarOps.Delete(t, 16, 32, 16);
        Check(removed == 0 && t.LengthSteps == 64 && t.Channels[0].Notes.Select(n => n.Step).SequenceEqual(new[] { 0, 16, 32, 48 }) && t.Channels[1].Notes[0].Length == 2, "arrange: delete bars removes the range and trims notes reaching into it");
        t.Channels[1].Notes[0].Length = 8;
        int dup = BarOps.Duplicate(t, 16, 32, max);
        Check(dup == 1 && t.LengthSteps == 80 && t.Channels[0].Notes.Select(n => (n.Step, n.Pitch)).SequenceEqual(new[] { (0, 60), (16, 61), (32, 61), (48, 62), (64, 63) }), "arrange: duplicate a bar repeats it and moves the rest");
        Check(BarOps.Duplicate(t, 0, t.LengthSteps, t.LengthSteps + 4) == -1 && t.LengthSteps == 80, "arrange: duplicate refuses to exceed the maximum length");
        var clip = BarOps.Copy(t, 0, 16);
        Check(clip.NoteCount == 2 && clip.Channels[1][0].Length == 2 && BarOps.Paste(t, clip, 64, false, max) == 2 && t.Channels[0].Notes.Last().Pitch == 60 && t.LengthSteps == 80, "arrange: copy / paste bars across all channels (replace)");
        t.Channels[0].Notes.RemoveAll(n => n.Step >= 48);
        t.Channels[1].Notes.RemoveAll(n => n.Step >= 48);
        t.LengthSteps = BarOps.LengthOfNotes(t, 16);
        Check(t.LengthSteps == 48, "arrange: trim to the last note rounds up to whole bars");
        BarOps.Duplicate(t, 0, t.LengthSteps, max);
        Check(t.LengthSteps == 96 && t.Channels[0].Notes.Count == 6, "arrange: doubling the song repeats everything");

        // copy a channel's range onto another channel; transpose
        var rep = BarOps.CopyChannel(t, studio, 0, 2, 0, 48, max);
        Check(rep.Placed == 3 && t.Channels[2].Notes.Count == 3 && t.Channels[0].Notes.Count == 6, $"arrange: copy channel range ({rep})");
        int folded = BarOps.Transpose(t.Channels[2].Notes, 12, 12, 108);
        Check(folded == 0 && t.Channels[2].Notes[0].Pitch == 72, "arrange: transpose an octave");
        Check(BarOps.Transpose(t.Channels[2].Notes, 48, 12, 108) == 3 && t.Channels[2].Notes.All(n => n.Pitch is >= 12 and <= 108), "arrange: transposing out of range folds back by octaves");

        // ---- solo is playback-only
        var show = ExampleSongs.Create(studio);
        string before = ProjectIO.ToJson(show);
        var copy = ProjectIO.Clone(show);
        BarOps.ApplySolo(copy, new[] { 0 });
        var solo = Renderer.Render(copy, studio, 0, 32, 0);
        var only = ProjectIO.Clone(show);
        for (int i = 1; i < only.Channels.Count; i++) only.Channels[i].Notes.Clear();
        Check(ProjectIO.ToJson(show) == before && copy.Channels.Skip(1).All(x => x.Muted) && !copy.Channels[0].Muted && solo.AsSpan().SequenceEqual(Renderer.Render(only, studio, 0, 32, 0)),
            "arrange: solo mutes the other channels of a copy and leaves the project untouched");
    }
}
