using ChipTuneStudio.Core;

namespace ChipTuneStudio.Cli;

// Checks for Music Macro Language (MML) parsing, single-track writing, exporting, and lossless round-tripping.
static partial class SelfTest
{
    static void MmlTests()
    {
        // 1. Multi-track classic MML with headers, loops, break '|', ties, dotted notes, named instruments, volume, gate, comments
        const string mml = """
            #title Castle Run
            #console nes
            #bpm 148
            ; Lead melody with loop + break + tie + dotted note
            A @"Lead" o5 l8 v14 [d f a > d < | c+4]2 d4.&d8 r4
            B @"Lead 25%" o4 l8 v10 [a4 f4]2 e2
            C @"Triangle Bass" o3 l8 v15 [d d > d < d]2 d2
            D @"Noise Snare" l8 v11 q4 n79 r n79 r n79 r n79 r
            """;
        var song = Mml.Parse(mml, null, out var rep);
        Check(song.Name == "Castle Run" && song.ConsoleId == "nes" && Math.Abs(song.Bpm - 148) < 0.01 && rep.ChannelsUsed == 4 && rep.Warnings.Count == 0,
            $"mml: parses multi-track NES song ({rep.NotesImported} notes on {rep.ChannelsUsed} channels, 0 warnings)");
        Check(ProjectIO.FindProblem(song) == null, "mml: parsed song passes structural validation");

        // Verify channel A notes: pass 1 = d5 f5 a5 d6 c#5(4), pass 2 = d5 f5 a5 d6 (skip c#5!), then d5(dotted4 + 8 = 8 steps)
        var chA = song.Channels[0].Notes.OrderBy(n => n.Step).ToList();
        Check(chA.Count == 10 && chA[0].Pitch == 74 && chA[3].Pitch == 86 && chA[4].Pitch == 73 && chA[4].Length == 4 && chA[9].Pitch == 74 && chA[9].Length == 8,
            $"mml: loop with '|' escape, octave shifts '>'/'<', dotted tie work ({chA.Count} notes on ch 0)");

        // Verify gate q4 on channel D (l8 = 2 steps, q4 = half = 1 step)
        var chD = song.Channels[3].Notes.OrderBy(n => n.Step).ToList();
        Check(chD.Count == 4 && chD.All(n => n.Pitch == 79 && n.Length == 1 && n.Volume == 11),
            "mml: direct MIDI note n79, volume v11 and gate q4 work");

        // 2. Polyphonic chords on studio console
        const string polyMml = """
            #title Studio Chords
            #console studio
            #bpm 120
            A @"Piano" o4 v12 (c e g)4 (f a > c <)4 (g b > d <)2
            """;
        var poly = Mml.Parse(polyMml, null, out var polyRep);
        Check(poly.ConsoleId == "studio" && poly.Channels[0].Notes.Count == 9 && polyRep.Warnings.Count == 0,
            "mml: polyphonic chords (c e g)4 parse all simultaneous voices on studio console");

        // 3. Mabinogi-style comma-separated MML@
        var mab = Mml.Parse("MML@ t132 o4 l4 c d e f, o3 l2 c g;", new MmlImportOptions { ConsoleId = "gb" }, out var mabRep);
        Check(mab.ConsoleId == "gb" && Math.Abs(mab.Bpm - 132) < 0.01 && mab.Channels[0].Notes.Count == 4 && mab.Channels[1].Notes.Count == 2,
            "mml: MML@ comma-separated multi-track format works");

        // 4. Single-track ParseTrack onto an existing song
        var existing = Consoles.Get("smsfm").CreateSong("Patch Test");
        int added = Mml.ParseTrack("@\"FM Harpsichord\" o4 l16 v12 [d f a > d <]2", existing, Consoles.Get("smsfm"), 1, 0, true, out var trRep);
        Check(added == 8 && existing.Channels[1].Notes.Count == 8 && existing.FindInstrument(existing.Channels[1].Instrument)?.Name == "FM Harpsichord",
            "mml: ParseTrack writes onto one channel and sets named instrument");

        // 5. Lossless round-trip: Export -> Parse preserves exact notes on a real built-in example (smsfm Graveyard Gauntlet!)
        var con = Consoles.Get("smsfm");
        var orig = ExampleSongs.Create(con);
        string exported = Mml.Export(orig, con);
        var back = Mml.Parse(exported, null, out var rtRep);
        Check(back.ConsoleId == orig.ConsoleId && Math.Abs(back.Bpm - orig.Bpm) < 0.01 && rtRep.Warnings.Count == 0,
            $"mml: export -> parse round-trip of '{orig.Name}' has 0 warnings ({exported.Length} chars)");
        bool exactMatch = true;
        for (int c = 0; c < orig.Channels.Count && exactMatch; c++)
        {
            var a = orig.Channels[c].Notes.OrderBy(n => n.Step).ThenBy(n => n.Pitch).ToList();
            var b = back.Channels[c].Notes.OrderBy(n => n.Step).ThenBy(n => n.Pitch).ToList();
            if (a.Count != b.Count) { exactMatch = false; break; }
            for (int k = 0; k < a.Count; k++)
                if (a[k].Step != b[k].Step || a[k].Pitch != b[k].Pitch || a[k].Volume != b[k].Volume) { exactMatch = false; break; }
        }
        Check(exactMatch, $"mml: export -> parse preserves all {orig.Channels.Sum(c => c.Notes.Count)} notes (steps, pitches, volumes) on {con.Id}");

        // 6. Hostile / deeply nested loops stay bounded without hanging
        var hostile = Mml.Parse("A [[[[[[[[[[c]99]99]99]99]99]99]99]99]99]99", null, out var hRep);
        Check(hostile.Channels[0].Notes.Count > 0 && hRep.Warnings.Count > 0, "mml: deeply nested hostile loops stay bounded with a warning");
    }
}
