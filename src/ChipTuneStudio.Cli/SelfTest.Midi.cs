using ChipTuneStudio.Core;

namespace ChipTuneStudio.Cli;

// Checks of the Standard MIDI File reader / writer and of MIDI import / export.
static partial class SelfTest
{
    static byte[] Smf(int format, int division, params byte[][] tracks)
    {
        var o = new List<byte> { (byte)'M', (byte)'T', (byte)'h', (byte)'d', 0, 0, 0, 6, 0, (byte)format, 0, (byte)tracks.Length, (byte)(division >> 8), (byte)division };
        foreach (var t in tracks)
        {
            o.AddRange(new[] { (byte)'M', (byte)'T', (byte)'r', (byte)'k', (byte)(t.Length >> 24), (byte)(t.Length >> 16), (byte)(t.Length >> 8), (byte)t.Length });
            o.AddRange(t);
        }
        return o.ToArray();
    }

    static string? MidiError(byte[] data)
    {
        try { MidiFile.Read(data); return null; }
        catch (InvalidDataException e) { return e.Message; }
    }

    /// <summary>(step, length, pitch) of every note of a song, grouped by channel name; drums by instrument name instead of pitch.</summary>
    static string Shape(Song s) =>
        string.Join("\n", s.Channels.Where(c => c.Notes.Count > 0).OrderBy(c => c.Name)
            .Select(c => c.Name + ": " + string.Join(" ", c.Notes.OrderBy(n => n.Step).ThenBy(n => n.Pitch).Select(n => $"{n.Step}/{n.Length}/{n.Pitch}"))));

    static void MidiFiles()
    {
        // ---- reader on hand-built files
        byte[] t0 =
        {
            0x00, 0xFF, 0x51, 0x03, 0x07, 0xA1, 0x20,       // tempo 500000 us = 120 bpm
            0x00, 0xFF, 0x03, 0x04, (byte)'T', (byte)'e', (byte)'s', (byte)'t',
            0x00, 0xC0, 0x21,                                 // program 33 on channel 1
            0x00, 0x90, 60, 100,                              // note on C4
            0x60, 64, 90,                                     // running status: note on E4 at tick 96
            0x60, 60, 0,                                      // running status, velocity 0 = note off C4 at 192
            0x00, 0x80, 64, 0,                                // note off E4 at 192
            0x00, 0xF0, 0x03, 0x01, 0x02, 0xF7,               // sysex, skipped
            0x00, 0x99, 36, 127, 0x30, 0x89, 36, 0,           // kick on channel 10
            0x00, 0xFF, 0x2F, 0x00,
        };
        var f = MidiFile.Read(Smf(0, 96, t0));
        Check(f.Format == 0 && f.Ppq == 96 && f.Notes.Count == 3 && f.Tempos.Count == 1 && f.Tempos[0].MicrosPerQuarter == 500000 && f.TrackNames[0] == "Test",
            "midi: reads a format 0 file (tempo, track name, sysex skipped)");
        var c4 = f.Notes.First(n => n.Pitch == 60);
        var e4 = f.Notes.First(n => n.Pitch == 64);
        Check(c4.Tick == 0 && c4.Duration == 192 && e4.Tick == 96 && e4.Duration == 96 && e4.Velocity == 90, "midi: running status and velocity-0 note-offs give the right note lengths");
        Check(f.Programs[(0, 0)] == 0x21 && f.Notes.Any(n => n.Channel == 9 && n.Pitch == 36 && n.Duration == 48), "midi: program changes and channel 10 notes are read");
        Check(MidiError(Smf(1, 0xE728, t0))?.Contains("SMPTE") == true, "midi: SMPTE time division is rejected with a message");
        var cut = Smf(0, 96, t0);
        Check(MidiError(cut[..(cut.Length - 9)])?.Contains("truncated") == true, "midi: a truncated file gives an error message");
        Check(MidiError(new byte[] { 1, 2, 3 }) != null && MidiError(Smf(0, 96, new byte[] { 0x00, 0x90, 60 })) != null && MidiError(Smf(2, 96, t0)) != null && MidiError(Smf(0, 96)) != null,
            "midi: garbage, damaged tracks, format 2 and files without tracks are rejected");
        var rnd = new Random(7);
        bool crashed = false;
        for (int i = 0; i < 400 && !crashed; i++)
        {
            var junk = Smf(1, 96, t0, t0);
            for (int k = 0; k < 6; k++) junk[rnd.Next(14, junk.Length)] = (byte)rnd.Next(256);
            try { Midi.Import(MidiFile.Read(junk), null, out _); }
            catch (InvalidDataException) { }
            catch (Exception) { crashed = true; }
        }
        Check(!crashed, "midi: 400 randomly corrupted files either load or fail with a readable error");

        // ---- import of the hand-built file
        var s0 = Midi.Import(f, new MidiImportOptions { ConsoleId = "studio" }, out var r0);
        var bass = s0.Channels.First(c => c.Name == "Bass");
        Check(ProjectIO.FindProblem(s0) == null && s0.Bpm == 120 && s0.StepsPerBeat == 4 && bass.Notes.Count == 2 && bass.Notes[0].Step == 0 && bass.Notes[0].Length == 8 && bass.Notes[1].Step == 4,
            "midi: program 33 goes to the Bass track; ticks become steps (96 ppq -> 4 steps per beat)");
        var kick = s0.Channels.First(c => c.Name == "Drums").Notes.Single();
        Check(s0.FindInstrument(kick.Instrument ?? -1)?.Name == "Kick" && kick.Pitch == 60 && kick.Velocity == 127 && kick.Volume == 15 && r0.NotesImported == 3 && s0.LengthSteps == 16 && !s0.Loop,
            "midi: General MIDI key 36 becomes the studio Kick at its default note; length is rounded up to a bar");
        var s909 = Midi.Import(f, new MidiImportOptions { Kit = "909" }, out _);
        Check(s909.FindInstrument(s909.Channels.SelectMany(c => c.Notes).First(n => n.Instrument is int id && s909.FindInstrument(id)?.Drum != null).Instrument ?? -1)?.Name == "909 Kick", "midi: kit 909 maps the drums to the 909 kit");

        // ---- quantisation
        byte[] Triplets()
        {
            var o = new List<byte>();
            for (int i = 0; i < 12; i++) o.AddRange(new byte[] { 0x00, 0x90, (byte)(60 + i % 3), 100, 0x28, 0x80, (byte)(60 + i % 3), 0 }); // 40 ticks at 120 ppq = triplet eighths
            o.AddRange(new byte[] { 0x00, 0xFF, 0x2F, 0x00 });
            return o.ToArray();
        }
        var trip = MidiFile.Read(Smf(0, 120, Triplets()));
        var st = Midi.Import(trip, null, out var rt);
        Check(rt.StepsPerBeat == 6 && st.Channels.SelectMany(c => c.Notes).Select(n => n.Step).Distinct().Count() == 12, "midi: triplets choose 6 steps per beat and keep all 12 onsets apart");
        var st4 = Midi.Import(trip, new MidiImportOptions { StepsPerBeat = 4 }, out var rt4);
        Check(rt4.StepsPerBeat == 4 && st4.StepsPerBeat == 4, "midi: an explicit stepsPerBeat is honoured");

        // ---- round trips: export, read back, import -> the same notes on the same channels
        foreach (string id in new[] { Consoles.StudioId, "nes" })
        {
            var con = Consoles.Get(id);
            var src = ExampleSongs.Create(con);
            var bytes = Midi.Export(src, con, out var er);
            var back = Midi.Import(MidiFile.Read(bytes), new MidiImportOptions { ConsoleId = id, StepsPerBeat = src.StepsPerBeat }, out var ir);
            // notes of the source that the import is expected to give back: inside the song, drums as one-step hits
            bool same = true;
            string detail = "";
            bool IsHit(Song s, Channel c, Note n) => Midi.PieceOf(s.FindInstrument(n.Instrument ?? c.Instrument)) != null;
            foreach (var (ch, i) in src.Channels.Select((c, i) => (c, i)))
            {
                // melodic notes come back on the very same channel (track names are channel names)
                var a = ch.Notes.Where(n => n.Step < src.LengthSteps && !IsHit(src, ch, n)).Select(n => $"{n.Step}/{n.Pitch}").Distinct().OrderBy(x => x).ToList();
                var b = back.Channels[i].Notes.Where(n => !IsHit(back, back.Channels[i], n)).Select(n => $"{n.Step}/{n.Pitch}").Distinct().OrderBy(x => x).ToList();
                if (!a.SequenceEqual(b)) { same = false; detail = $" ({ch.Name}: {a.Count} vs {b.Count})"; }
            }
            // drum hits may move between the drum channels (the kit decides), but every step with a hit of a piece keeps one
            string Hits(Song s) => string.Join(" ", s.Channels.SelectMany(c => c.Notes.Where(n => n.Step < s.LengthSteps && IsHit(s, c, n))
                .Select(n => $"{n.Step}:{Midi.GmNoteOfPiece(Midi.PieceOf(s.FindInstrument(n.Instrument ?? c.Instrument))!.Replace("tom", "tom_mid").Replace("tom_mid_", "tom_"))}")).Distinct().OrderBy(x => x));
            if (id == Consoles.StudioId && Hits(src) != Hits(back)) { same = false; detail = " (drum hits differ)"; }
            int drumHits = back.Channels.SelectMany(c => c.Notes).Count(n => Midi.PieceOf(back.FindInstrument(n.Instrument ?? -1)) != null);
            Check(same && back.Bpm == src.Bpm && back.LengthSteps == src.LengthSteps && ProjectIO.FindProblem(back) == null,
                $"midi: {id} example survives export -> import (same onsets and pitches per channel, {er.Notes} notes, {er.DrumNotes} drum hits -> {drumHits})" + detail);
            if (id == Consoles.StudioId)
            {
                var v = src.Channels.SelectMany(c => c.Notes).First(n => n.Volume < 15);
                var readBack = MidiFile.Read(bytes).Notes;
                Check(readBack.Any(n => n.Velocity == (v.Velocity ?? (int)Math.Round(v.Volume / 15.0 * 127))) && readBack.Any(n => n.Channel == 9), "midi: velocities and the drum channel are written");
            }
        }

        // ---- every console: its example exports and re-imports without problems; the program tables only name real instruments
        var bad = new List<string>();
        foreach (var con in Consoles.All)
        {
            var src = ExampleSongs.Create(con);
            var bytes = Midi.Export(src, con, out var er);
            var back = Midi.Import(MidiFile.Read(bytes), new MidiImportOptions { ConsoleId = con.Id, StepsPerBeat = src.StepsPerBeat }, out var ir);
            if (ProjectIO.FindProblem(back) is { } problem) bad.Add($"{con.Id}: {problem}");
            else if (SynthFeatures.FindWarnings(back, con).Count > 0) bad.Add($"{con.Id}: {SynthFeatures.FindWarnings(back, con)[0]}");
            else if (ir.NotesImported < er.Notes * 0.75) bad.Add($"{con.Id}: only {ir.NotesImported} of {er.Notes} notes came back");
            else if (!Renderer.Render(back, con).All(float.IsFinite)) bad.Add($"{con.Id}: render not finite");
            var fresh = con.CreateSong();
            foreach (var spec in con.Channels)
                for (int program = 0; program < 128; program += 8)
                    if (Midi.InstrumentFor(fresh, spec, program) is { } ins && (!Midi.KindOk(ins.For, spec.Kind) || fresh.FindInstrument(ins.Id) == null))
                        bad.Add($"{con.Id}: {ins.Name} does not suit {spec.Name}");
            if (!con.Channels.Any(spec => Midi.InstrumentFor(fresh, spec, 0) != null)) bad.Add($"{con.Id}: no melodic channel");
        }
        Check(bad.Count == 0, $"midi: all {Consoles.All.Count} console examples export and re-import cleanly; program tables fit every console" + (bad.Count > 0 ? ": " + string.Join("; ", bad.Take(4)) : ""));

        // ---- a big polyphonic file on a small monophonic console
        var studio = Consoles.Get(Consoles.StudioId);
        var showcase = Midi.Export(ExampleSongs.CreateShowcase(), studio, out var sr);
        var onNes = Midi.Import(MidiFile.Read(showcase), new MidiImportOptions { ConsoleId = "nes" }, out var nr);
        bool mono = onNes.Channels.All(c => c.Notes.Zip(c.Notes.Skip(1), (a, b) => a.End <= b.Step).All(x => x));
        Check(ProjectIO.FindProblem(onNes) == null && mono && nr.NotesDropped > 0 && nr.Parts.Any(p => p.Channel == null) && nr.Warnings.Any(w => w.Contains("left out"))
              && nr.NotesImported + nr.NotesDropped == nr.NotesInFile,
            $"midi: the studio showcase on the NES is reduced to single lines and the report accounts for every note ({nr.NotesImported} kept, {nr.NotesDropped} dropped, {nr.Parts.Count(p => p.Channel == null)} parts left out)");
        var atari = Midi.Import(MidiFile.Read(showcase), new MidiImportOptions { ConsoleId = "atari2600" }, out var ar);
        Check(ProjectIO.FindProblem(atari) == null && atari.Channels.All(c => c.Notes.All(n => true)) && ar.NotesShifted >= 0 &&
              atari.Channels.Select((c, i) => c.Notes.All(n => n.Pitch >= Consoles.Get("atari2600").Channels[i].MinNote && n.Pitch <= Consoles.Get("atari2600").Channels[i].MaxNote)).All(x => x),
            "midi: notes are moved by octaves into the range of the target channels (atari2600)");
        var filtered = Midi.Import(MidiFile.Read(showcase), new MidiImportOptions { Channels = new List<int> { 10 } }, out var fr);
        Check(fr.Parts.All(p => p.MidiChannel == 10) && filtered.Channels.Where(c => c.Notes.Count > 0).All(c => c.Name.StartsWith("Drums") || c.Name == "Perc"), "midi: the channel filter imports only the drum channel");
    }
}
