namespace ChipTuneStudio.Core.GameMusic;

// Game music files hold a program (NSF, SPC) or a register log (VGM), not notes. The decoders turn chip register
// state into "what each channel sounds like right now" and feed it to a NoteTracker, which decides where notes start
// and end. TempoFinder then lays a beat grid over the note starts so the notes can become steps of a song.

/// <summary>A note heard on one chip channel, in seconds.</summary>
public sealed class FoundNote
{
    public int Part { get; set; }
    public double Start { get; set; }
    public double End { get; set; }
    public int Pitch { get; set; }
    public int Velocity { get; set; }
    /// <summary>Chip-specific sound id (SNES sample number, ...); -1 = none.</summary>
    public int Sound { get; set; } = -1;
}

/// <summary>One chip channel (or the drums found on it).</summary>
public sealed class FoundPart
{
    public string Name { get; set; } = "";
    /// <summary>General MIDI program used to choose an instrument (ignored for drums).</summary>
    public int Program { get; set; } = 80;
    public bool Drums { get; set; }
}

public sealed class NoteTracker
{
    /// <summary>Notes shorter than this are register glitches, not music.</summary>
    public const double MinNoteSeconds = 0.008;

    public List<FoundPart> Parts { get; } = new();
    public List<FoundNote> Notes { get; } = new();
    readonly Dictionary<int, (FoundNote Note, int LastVelocity)> open = new();

    public int AddPart(string name, int program, bool drums = false)
    {
        Parts.Add(new FoundPart { Name = name, Program = program, Drums = drums });
        return Parts.Count - 1;
    }

    public static double MidiOf(double hz) => hz > 0 ? 69 + 12 * Math.Log2(hz / 440.0) : double.NaN;

    /// <summary>
    /// The state of a melodic channel at a moment. pitch: fractional MIDI note (NaN = no pitch); velocity 0 = silent;
    /// trigger = the chip (re)started the note (key-on). A new note starts on a trigger, when the pitch moves more than
    /// about half a semitone from the note's pitch (so vibrato stays one note) or when the volume jumps up sharply (a
    /// driver restarting its software envelope).
    /// </summary>
    public void Update(int part, double time, double pitch, int velocity, bool trigger, int sound = -1)
    {
        bool sounding = velocity > 0 && double.IsFinite(pitch) && pitch >= 0 && pitch <= 127;
        if (open.TryGetValue(part, out var o))
        {
            if (!sounding) { Close(part, time); return; }
            bool fresh = trigger || Math.Abs(pitch - o.Note.Pitch) > 0.6 || velocity > o.LastVelocity + Math.Max(8, o.LastVelocity / 2)
                         || (sound >= 0 && sound != o.Note.Sound);
            if (!fresh)
            {
                // the loudest moment of the attack is the note's velocity
                if (time - o.Note.Start < 0.06) o.Note.Velocity = Math.Max(o.Note.Velocity, velocity);
                open[part] = (o.Note, velocity);
                return;
            }
            Close(part, time);
        }
        else if (!sounding) return;
        var n = new FoundNote { Part = part, Start = time, End = time, Pitch = (int)Math.Round(pitch), Velocity = Math.Clamp(velocity, 1, 127), Sound = sound };
        open[part] = (n, velocity);
    }

    /// <summary>A drum hit (one-shot) on a drum part, as a General MIDI percussion key.</summary>
    public void Hit(int part, double time, int key, int velocity, double length = 0.1) =>
        Notes.Add(new FoundNote { Part = part, Start = time, End = time + length, Pitch = key, Velocity = Math.Clamp(velocity, 1, 127) });

    void Close(int part, double time)
    {
        var (n, _) = open[part];
        open.Remove(part);
        n.End = time;
        if (n.End - n.Start >= MinNoteSeconds) Notes.Add(n);
    }

    /// <summary>End every sounding note (the end of the file).</summary>
    public void Finish(double time)
    {
        foreach (int p in open.Keys.ToList()) Close(p, time);
        Notes.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.Part.CompareTo(b.Part));
    }
}

/// <summary>A beat grid laid over the music: seconds -> beats.</summary>
public sealed record TempoGuess(double Bpm, double RowSeconds, int RowsPerBeat, double Offset, double Fit)
{
    /// <summary>Position in beats of a time in seconds (0 = the first note).</summary>
    public double BeatOf(double seconds) => (seconds - Offset) / RowSeconds / RowsPerBeat;
}

public static class TempoFinder
{
    /// <summary>
    /// Finds the rhythm grid of the music from its note starts: the longest "row" length that (nearly) every note start
    /// falls on, refined by a least-squares fit over the whole piece, then a beat of 1, 2, 4 or 8 rows (3 / 6 for
    /// triplet feels) that gives a tempo between 75 and 170 bpm. Fit = share of note starts on the grid.
    /// </summary>
    public static TempoGuess Guess(IEnumerable<double> onsetTimes)
    {
        var all = onsetTimes.Where(double.IsFinite).OrderBy(t => t).ToList();
        var on = new List<double>();
        foreach (double t in all) if (on.Count == 0 || t - on[^1] > 0.004) on.Add(t);
        if (on.Count < 6) return new TempoGuess(120, 0.125, 4, on.Count > 0 ? on[0] : 0, 0);

        double first = on[0];
        const double tol = 0.011; // a little more than half a 60 Hz frame
        // coarse scan over the first 15 seconds (a small error in the row length adds up over a long piece)
        var head = on.Where(t => t - first <= 15).ToList();
        if (head.Count < 6) head = on.Take(Math.Min(on.Count, 64)).ToList();
        var scores = new List<(double D, double Score, double Phase)>();
        for (double d = 0.06; d <= 0.6; d += 0.0002)
        {
            double phase = Phase(head, d);
            scores.Add((d, Score(head, d, phase, tol), phase));
        }
        double best = scores.Max(s => s.Score);
        double need = best >= 0.95 ? 0.95 : best - 0.04;
        var pick = scores.Where(s => s.Score >= need).MaxBy(s => s.D);

        // refine row length and phase on ever longer stretches: t = phase + row * n
        double row = pick.D, ph = pick.Phase;
        foreach (double span in new[] { 15.0, 30, 60, 120, double.MaxValue })
        {
            var part = on.Where(t => t - first <= span).ToList();
            var pts = new List<(double N, double T)>();
            foreach (double t in part)
            {
                double n = Math.Round((t - ph) / row);
                if (Math.Abs(t - (ph + n * row)) <= tol * 1.5) pts.Add((n, t));
            }
            if (pts.Count < 4) break;
            double mn = pts.Average(p => p.N), mt = pts.Average(p => p.T);
            double sxx = pts.Sum(p => (p.N - mn) * (p.N - mn));
            if (sxx <= 0) break;
            double slope = pts.Sum(p => (p.N - mn) * (p.T - mt)) / sxx;
            if (slope <= 0 || Math.Abs(slope - row) > row * 0.05) break;
            row = slope; ph = mt - slope * mn;
        }
        double fit = Score(on, row, ph, tol);

        // beat = 4 rows when that gives a usual game tempo (90..180 bpm), else 2, 8, 1, 16 (or 3 / 6 / 12 for triplet
        // grids); failing that the same in 60..240 bpm
        int rows = 0;
        foreach (var (lo, hi) in new[] { (90.0, 180.0), (60.0, 240.0) })
        {
            foreach (int r in new[] { 4, 2, 8, 1, 16, 3, 6, 12 })
                if (60 / (row * r) is double bpm && bpm >= lo && bpm < hi) { rows = r; break; }
            if (rows > 0) break;
        }
        if (rows == 0) rows = 4;
        // the first note lands on beat 0
        double offset = ph + row * Math.Round((first - ph) / row);
        if (offset > first + 0.002) offset -= row;
        return new TempoGuess(60 / (row * rows), row, rows, offset, fit);
    }

    static double Phase(List<double> on, double d)
    {
        double sx = 0, sy = 0;
        foreach (double t in on) { double a = 2 * Math.PI * (t / d); sx += Math.Cos(a); sy += Math.Sin(a); }
        double ang = Math.Atan2(sy, sx);
        if (ang < 0) ang += 2 * Math.PI;
        return ang / (2 * Math.PI) * d;
    }

    static double Score(List<double> on, double d, double phase, double tol)
    {
        int ok = 0;
        foreach (double t in on)
        {
            double x = (t - phase) / d;
            if (Math.Abs(x - Math.Round(x)) * d <= tol) ok++;
        }
        return (double)ok / on.Count;
    }
}
