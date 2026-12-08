using ChipTuneStudio.Core;

namespace ChipTuneStudio.Cli;

// Checks of the hand-editing rules (NoteEdit) and the undo history the piano roll uses.
static partial class SelfTest
{
    static Note N(int step, int length, int pitch, int volume = 15) => new() { Step = step, Length = length, Pitch = pitch, Volume = volume };
    static string Sig(Channel c) => string.Join(" ", c.Notes.OrderBy(n => n.Step).ThenBy(n => n.Pitch).Select(n => $"{n.Step}/{n.Length}/{n.Pitch}"));

    static void Editing()
    {
        // ---- move: clamped as a block, shape kept
        var block = new List<Note> { N(2, 2, 60), N(4, 2, 64), N(6, 4, 67) };
        Check(NoteEdit.ClampMove(block, -5, 0, 64, 12, 108) == (-2, 0), "editing: a block moved left stops at step 0 as a whole");
        Check(NoteEdit.ClampMove(block, 100, 0, 64, 12, 108) == (57, 0), "editing: a block moved right keeps its last note inside the song");
        Check(NoteEdit.ClampMove(block, 0, 50, 64, 12, 108) == (0, 41) && NoteEdit.ClampMove(block, 0, -80, 64, 12, 108) == (0, -48), "editing: a block moved up / down stops at the pitch limits");
        Check(NoteEdit.ClampMove(new List<Note>(), 3, 3, 64, 12, 108) == (0, 0), "editing: moving nothing is a no-op");

        // ---- settle: monophonic channel trims what a moved note lands on; polyphonic keeps chords
        var mono = new Channel();
        foreach (var n in new[] { N(0, 4, 60), N(4, 4, 62), N(8, 4, 64) }) mono.Place(n, 1);
        var moved = mono.Notes[2];
        moved.Step = 2;
        var alive = NoteEdit.Settle(mono, new[] { moved }, 1);
        Check(alive.Count == 1 && Sig(mono) == "0/2/60 2/4/64", $"editing: mono channel - a note moved onto others trims / replaces them ({Sig(mono)})");
        var poly = new Channel();
        foreach (var n in new[] { N(0, 4, 60), N(0, 4, 64), N(4, 4, 60) }) poly.Place(n, 8);
        var top = poly.Notes.First(n => n.Pitch == 64);
        top.Step = 4; top.Pitch = 67;
        NoteEdit.Settle(poly, new[] { top }, 8);
        Check(Sig(poly) == "0/4/60 4/4/60 4/4/67", $"editing: polyphonic channel - a moved note joins a chord ({Sig(poly)})");
        var same = poly.Notes.First(n => n.Pitch == 67);
        same.Pitch = 60; same.Step = 2;
        NoteEdit.Settle(poly, new[] { same }, 8);
        Check(Sig(poly) == "0/2/60 2/4/60", $"editing: polyphonic channel - same pitch overlapping is trimmed / replaced ({Sig(poly)})");

        // ---- resize
        var rs = new List<Note> { N(0, 2, 60), N(4, 1, 62) };
        Check(NoteEdit.Resize(rs, 2) && rs[0].Length == 4 && rs[1].Length == 3, "editing: resize +2 lengthens every note");
        Check(NoteEdit.Resize(rs, -10) && rs.All(n => n.Length == 1) && !NoteEdit.Resize(rs, -1), "editing: resize never goes below one step");

        // ---- paste: range folding, mono reduction, length limit, report
        var clip = new List<Note> { N(10, 2, 60), N(10, 2, 64), N(12, 2, 100), N(14, 4, 20) };
        var dst = new Channel();
        var placed = NoteEdit.Paste(dst, clip, 0, 48, 84, 8, 1000, out var rep);
        Check(placed.Count == 4 && rep.Placed == 4 && rep.Shifted == 2 && Sig(dst) == "0/2/60 0/2/64 2/2/76 4/4/56", $"editing: paste starts at the target step and folds pitches into the range ({Sig(dst)}; {rep})");
        Check(clip[0].Step == 10 && !dst.Notes.Any(clip.Contains), "editing: paste places copies, the clipboard is untouched");
        var monoDst = new Channel();
        monoDst.Place(N(1, 4, 50), 1);
        NoteEdit.Paste(monoDst, clip, 0, 0, 127, 1, 1000, out rep);
        Check(rep.Placed == 3 && rep.Dropped == 1 && monoDst.Notes.Count == 3 && monoDst.Notes.All(n => n.Pitch != 60 && n.Pitch != 50), $"editing: paste on a mono channel keeps the top note per onset and replaces what was there ({Sig(monoDst)}; {rep})");
        var edge = new Channel();
        NoteEdit.Paste(edge, clip, 96, 0, 127, 8, 100, out rep);
        Check(rep.Placed == 3 && rep.Dropped == 1, $"editing: notes starting beyond the maximum length are dropped and reported ({rep})");
        Check(NoteEdit.Paste(new Channel(), new List<Note>(), 0, 0, 127, 8, 100, out rep).Count == 0 && rep.Placed == 0, "editing: pasting an empty clipboard does nothing");
        Check(NoteEdit.LengthFor(70, 4, 64, 1000) == 80 && NoteEdit.LengthFor(60, 4, 64, 1000) == 64 && NoteEdit.LengthFor(5000, 4, 64, 1000) == 1000, "editing: the song grows by whole bars to hold pasted notes, up to the limit");

        // ---- rubber band
        var band = new Channel();
        foreach (var n in new[] { N(0, 4, 60), N(4, 4, 62), N(8, 2, 72), N(3, 1, 80) }) band.Place(n, 8);
        Check(NoteEdit.InRect(band, 5, 2, 59, 63).Count == 2 && NoteEdit.InRect(band, 0, 100, 70, 90).Count == 2 && NoteEdit.InRect(band, 20, 30, 0, 127).Count == 0, "editing: box selection takes every note that touches the box");
        Check(NoteEdit.FoldPitch(30, 48, 84) == 54 && NoteEdit.FoldPitch(100, 48, 84) == 76 && NoteEdit.FoldPitch(90, 60, 62) == 62, "editing: pitches fold into a range by octaves (clamped in a narrow range)");

        // ---- scale mask
        var cMajor = Scales.Mask(0, 0);
        Check(cMajor.Count(b => b) == 7 && cMajor[0] && cMajor[4] && cMajor[7] && !cMajor[1] && Scales.Mask(9, 1).SequenceEqual(cMajor), "editing: scale masks (A minor has the notes of C major)");

        // ---- undo history
        var h = new UndoHistory<string>(3);
        h.Push("s0", "a", null, 0);
        h.Push("s1", "b", null, 10);
        Check(h.CanUndo && !h.CanRedo && h.UndoLabel == "b", "undo: steps are recorded with their labels");
        Check(h.TryUndo("s2", out var st, out var lb) && st == "s1" && lb == "b" && h.RedoLabel == "b", "undo: returns the state before the last step");
        Check(h.TryUndo("s1", out st, out _) && st == "s0" && !h.CanUndo, "undo: walks back to the first state");
        Check(h.TryRedo("s0", out st, out _) && st == "s1" && h.TryRedo("s1", out st, out _) && st == "s2" && !h.CanRedo, "undo: redo walks forward again");
        h.TryUndo("s2", out _, out _);
        h.Push("s1", "c", null, 20);
        Check(!h.CanRedo && h.UndoLabel == "c", "undo: a new change discards the redo steps");
        var m = new UndoHistory<string>(10);
        m.Push("g0", "gauge", "vol", 0);
        bool merged1 = !m.Push("g1", "gauge", "vol", 300), merged2 = !m.Push("g2", "gauge", "vol", 900);
        bool separate = m.Push("g3", "gauge", "vol", 5000), other = m.Push("g4", "other", "pan", 5100);
        Check(merged1 && merged2 && separate && other && m.UndoCount == 3, "undo: quick changes with the same key merge into one step, slow or different ones do not");
        m.TryUndo("g5", out _, out _); m.TryUndo("x", out _, out _);
        Check(m.TryUndo("y", out st, out _) && st == "g0", "undo: a merged step returns to the state before the first change");
        m.Push("z", "gauge", "vol", 6000); m.Seal();
        Check(m.Push("z2", "gauge", "vol", 6001), "undo: Seal ends merging (mouse released)");
        var cap = new UndoHistory<int>(3);
        for (int i = 0; i < 10; i++) cap.Push(i, "s" + i, null, i);
        Check(cap.UndoCount == 3 && cap.TryUndo(10, out int v, out _) && v == 9 && cap.TryUndo(9, out v, out _) && cap.TryUndo(8, out v, out _) && v == 7 && !cap.TryUndo(7, out _, out _), "undo: the history is bounded and drops the oldest steps");
    }
}
