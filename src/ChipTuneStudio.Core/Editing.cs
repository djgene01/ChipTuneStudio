namespace ChipTuneStudio.Core;

// Hand-editing rules shared by the piano roll, the step sequencer and anything else that edits notes with the mouse or
// keyboard: selection moves, resizes, copy / paste between channels, and the undo history. No UI types here, so the
// rules can be tested without a window (see "chiptune-cli selftest").

/// <summary>What a paste / move could and could not do.</summary>
public sealed record EditReport(int Placed, int Dropped, int Shifted, int Trimmed)
{
    public override string ToString()
    {
        var parts = new List<string> { $"{Placed} placed" };
        if (Dropped > 0) parts.Add($"{Dropped} dropped");
        if (Shifted > 0) parts.Add($"{Shifted} octave-shifted");
        if (Trimmed > 0) parts.Add($"{Trimmed} trimmed");
        return string.Join(", ", parts);
    }
}

public static class NoteEdit
{
    public static Note Clone(Note n) =>
        new() { Step = n.Step, Length = n.Length, Pitch = n.Pitch, Volume = n.Volume, Instrument = n.Instrument, Velocity = n.Velocity, Pan = n.Pan };

    public static List<Note> Clone(IEnumerable<Note> notes) => notes.Select(Clone).ToList();

    /// <summary>Bring a pitch into [min, max] by whole octaves (clamped when the range is narrower than an octave).</summary>
    public static int FoldPitch(int pitch, int min, int max)
    {
        if (max - min >= 11)
        {
            while (pitch < min) pitch += 12;
            while (pitch > max) pitch -= 12;
        }
        return Math.Clamp(pitch, min, max);
    }

    /// <summary>
    /// The largest part of a move (dStep, dPitch) that keeps every note inside the song (step 0 .. songLength-1) and
    /// inside [minPitch, maxPitch]: a block that hits an edge stops as a whole, so its shape is kept.
    /// </summary>
    public static (int dStep, int dPitch) ClampMove(IReadOnlyCollection<Note> notes, int dStep, int dPitch, int songLength, int minPitch, int maxPitch)
    {
        if (notes.Count == 0) return (0, 0);
        int lo = notes.Min(n => n.Step), hi = notes.Max(n => n.Step), pLo = notes.Min(n => n.Pitch), pHi = notes.Max(n => n.Pitch);
        dStep = Math.Clamp(dStep, -lo, Math.Max(-lo, songLength - 1 - hi));
        dPitch = Math.Clamp(dPitch, Math.Min(0, minPitch - pLo), Math.Max(0, maxPitch - pHi));
        return (dStep, dPitch);
    }

    /// <summary>Change the length of every note by <paramref name="delta"/> steps (never below 1).</summary>
    public static bool Resize(IEnumerable<Note> notes, int delta)
    {
        bool changed = false;
        foreach (var n in notes)
        {
            int len = Math.Max(1, n.Length + delta);
            if (len != n.Length) { n.Length = len; changed = true; }
        }
        return changed;
    }

    /// <summary>
    /// Resolve overlaps after notes of a channel were moved, resized or added in place: each of them is placed again
    /// with the channel's rule (monophonic: whatever it overlaps is trimmed or removed; polyphonic: only a note of the
    /// same pitch). Returns the edited notes that are still on the channel.
    /// </summary>
    public static List<Note> Settle(Channel ch, IReadOnlyCollection<Note> edited, int polyphony)
    {
        var set = new HashSet<Note>(edited, ReferenceEqualityComparer.Instance);
        ch.Notes.RemoveAll(set.Contains);
        foreach (var n in edited.OrderBy(n => n.Step).ThenBy(n => n.Pitch))
        {
            if (n.Length < 1) n.Length = 1;
            ch.Place(n, polyphony);
        }
        var alive = new HashSet<Note>(ch.Notes, ReferenceEqualityComparer.Instance);
        return edited.Where(alive.Contains).ToList();
    }

    /// <summary>
    /// Paste copies of <paramref name="clip"/> onto a channel so that the earliest note starts at <paramref name="atStep"/>.
    /// Pitches outside the channel's range are octave-shifted into it; notes that would start at or after
    /// <paramref name="maxSteps"/> are dropped; on a monophonic channel only one note per onset survives (the highest),
    /// and overlaps are trimmed. Returns the notes that were placed.
    /// </summary>
    public static List<Note> Paste(Channel ch, IReadOnlyList<Note> clip, int atStep, int minPitch, int maxPitch, int polyphony, int maxSteps, out EditReport report)
    {
        var placed = new List<Note>();
        if (clip.Count == 0) { report = new EditReport(0, 0, 0, 0); return placed; }
        int origin = clip.Min(n => n.Step), dropped = 0, shifted = 0;
        var copies = new List<Note>();
        foreach (var src in clip)
        {
            var n = Clone(src);
            n.Step = atStep + (src.Step - origin);
            if (n.Step < 0 || n.Step >= maxSteps) { dropped++; continue; }
            int p = FoldPitch(n.Pitch, minPitch, maxPitch);
            if (p != n.Pitch) { n.Pitch = p; shifted++; }
            copies.Add(n);
        }
        if (polyphony <= 1)
        {
            // one note per onset: keep the top line, like the MIDI import does
            var top = copies.GroupBy(n => n.Step).Select(g => g.OrderByDescending(n => n.Pitch).First()).ToList();
            dropped += copies.Count - top.Count;
            copies = top;
        }
        else
        {
            // same pitch on the same step twice (after octave folding): keep one
            var unique = copies.GroupBy(n => (n.Step, n.Pitch)).Select(g => g.First()).ToList();
            dropped += copies.Count - unique.Count;
            copies = unique;
        }
        var lengths = copies.ToDictionary(n => n, n => n.Length, (IEqualityComparer<Note>)ReferenceEqualityComparer.Instance);
        foreach (var n in copies.OrderBy(n => n.Step).ThenBy(n => n.Pitch)) ch.Place(n, polyphony);
        var alive = new HashSet<Note>(ch.Notes, ReferenceEqualityComparer.Instance);
        int trimmed = 0;
        foreach (var n in copies)
        {
            if (!alive.Contains(n)) { dropped++; continue; }
            if (n.Length != lengths[n]) trimmed++;
            placed.Add(n);
        }
        report = new EditReport(placed.Count, dropped, shifted, trimmed);
        return placed;
    }

    /// <summary>Notes of a channel that touch the rectangle [stepA, stepB] x [pitchA, pitchB] (inclusive, any corner order).</summary>
    public static List<Note> InRect(Channel ch, int stepA, int stepB, int pitchA, int pitchB)
    {
        int s0 = Math.Min(stepA, stepB), s1 = Math.Max(stepA, stepB), p0 = Math.Min(pitchA, pitchB), p1 = Math.Max(pitchA, pitchB);
        return ch.Notes.Where(n => n.Pitch >= p0 && n.Pitch <= p1 && n.Step <= s1 && n.End > s0).ToList();
    }

    /// <summary>The song length (whole bars) needed to hold a note ending at <paramref name="endStep"/>.</summary>
    public static int LengthFor(int endStep, int stepsPerBeat, int currentLength, int maxSteps)
    {
        if (endStep <= currentLength) return currentLength;
        int bar = Math.Max(1, stepsPerBeat) * 4;
        return Math.Min(maxSteps, (endStep + bar - 1) / bar * bar);
    }
}

/// <summary>
/// Bounded undo / redo history of whole-state snapshots. The owner keeps the snapshot of the current state ("present");
/// every committed change hands in the state from before it. Changes with the same non-null merge key that follow each
/// other within the merge window (a gauge being dragged, a held arrow key) become one step.
/// </summary>
public sealed class UndoHistory<T>
{
    readonly LinkedList<(T state, string label)> _undo = new(), _redo = new();
    string? _lastKey;
    long _lastTicks;

    public int Capacity { get; }
    /// <summary>Changes with the same merge key closer together than this are one step (milliseconds).</summary>
    public int MergeWindowMs { get; set; } = 900;

    public UndoHistory(int capacity = 100) { Capacity = Math.Max(1, capacity); }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;
    /// <summary>Label of the step Undo would take back / Redo would do again (null if none).</summary>
    public string? UndoLabel => _undo.Count > 0 ? _undo.Last!.Value.label : null;
    public string? RedoLabel => _redo.Count > 0 ? _redo.Last!.Value.label : null;

    /// <summary>
    /// Record a change: <paramref name="before"/> is the state it started from. Returns false when the change was merged
    /// into the previous step (the earlier "before" stays the one undo returns to).
    /// </summary>
    public bool Push(T before, string label, string? mergeKey = null, long? nowMs = null)
    {
        long now = nowMs ?? Environment.TickCount64;
        _redo.Clear();
        if (mergeKey != null && mergeKey == _lastKey && _undo.Count > 0 && now - _lastTicks <= MergeWindowMs)
        {
            _lastTicks = now;
            return false;
        }
        _undo.AddLast((before, label));
        while (_undo.Count > Capacity) _undo.RemoveFirst();
        _lastKey = mergeKey;
        _lastTicks = now;
        return true;
    }

    /// <summary>Stop merging into the last step (e.g. the mouse button was released).</summary>
    public void Seal() => _lastKey = null;

    /// <summary>Take the last step back: hand in the present state, get the state to restore.</summary>
    public bool TryUndo(T present, out T state, out string label)
    {
        if (_undo.Count == 0) { state = default!; label = ""; return false; }
        (state, label) = _undo.Last!.Value;
        _undo.RemoveLast();
        _redo.AddLast((present, label));
        _lastKey = null;
        return true;
    }

    public bool TryRedo(T present, out T state, out string label)
    {
        if (_redo.Count == 0) { state = default!; label = ""; return false; }
        (state, label) = _redo.Last!.Value;
        _redo.RemoveLast();
        _undo.AddLast((present, label));
        _lastKey = null;
        return true;
    }

    public void Clear() { _undo.Clear(); _redo.Clear(); _lastKey = null; }
}

/// <summary>Scale helper for the piano roll's (purely visual) scale highlight.</summary>
public static class Scales
{
    public static readonly string[] Names = { "major", "minor", "pentatonic major", "pentatonic minor", "blues", "dorian", "mixolydian", "harmonic minor" };
    static readonly int[][] Steps =
    {
        new[] { 0, 2, 4, 5, 7, 9, 11 }, new[] { 0, 2, 3, 5, 7, 8, 10 }, new[] { 0, 2, 4, 7, 9 }, new[] { 0, 3, 5, 7, 10 },
        new[] { 0, 3, 5, 6, 7, 10 }, new[] { 0, 2, 3, 5, 7, 9, 10 }, new[] { 0, 2, 4, 5, 7, 9, 10 }, new[] { 0, 2, 3, 5, 7, 8, 11 },
    };
    public static readonly string[] Roots = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

    /// <summary>Which of the 12 pitch classes belong to the scale (index 0 = C).</summary>
    public static bool[] Mask(int root, int scale)
    {
        var mask = new bool[12];
        if (scale < 0 || scale >= Steps.Length) return mask;
        foreach (int s in Steps[scale]) mask[((root % 12 + 12) % 12 + s) % 12] = true;
        return mask;
    }
}
