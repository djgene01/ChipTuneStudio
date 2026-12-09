using System.Globalization;

namespace ChipTuneStudio.Core.GameMusic;

public sealed class GameMusicOptions
{
    /// <summary>Console of the new song; null / empty = the console of the file's sound chip (nes, vrc6, snes, genesis, sms, x68000).</summary>
    public string? ConsoleId { get; set; }
    /// <summary>Song number inside the file, 1-based (NSF files hold many); 0 = the file's default.</summary>
    public int Track { get; set; }
    /// <summary>How long to play the file; 0 = automatic (VGM: the whole log, SPC: its tag length, NSF: 150 s).</summary>
    public double Seconds { get; set; }
    /// <summary>Keep only the first pass when the music loops (default true).</summary>
    public bool CutLoop { get; set; } = true;
    /// <summary>Tempo to use instead of the detected one (0 = detect).</summary>
    public double Bpm { get; set; }
    public int StepsPerBeat { get; set; }
    public string Kit { get; set; } = "default";
    public string? Name { get; set; }
}

public sealed record GameMusicInfo(string Format, string Title, string Game, string Artist, int Tracks, int DefaultTrack, string Console);

public sealed class GameChannelReport
{
    public string Name { get; set; } = "";
    public bool Drums { get; set; }
    public int Notes { get; set; }
    public string? LowestNote { get; set; }
    public string? HighestNote { get; set; }
}

public sealed class GameMusicReport
{
    public string Format { get; set; } = "";
    public string Chips { get; set; } = "";
    public string Title { get; set; } = "";
    public string Game { get; set; } = "";
    public string Artist { get; set; } = "";
    public int Track { get; set; }
    public int Tracks { get; set; } = 1;
    public string Console { get; set; } = "";
    /// <summary>Seconds of music that were followed.</summary>
    public double SecondsPlayed { get; set; }
    public double Bpm { get; set; }
    /// <summary>The finest rhythm step found in the music, in seconds.</summary>
    public double RowSeconds { get; set; }
    public int RowsPerBeat { get; set; }
    /// <summary>NSF: frames per row (the tracker "speed"), when the rows are a whole number of frames.</summary>
    public double? FramesPerRow { get; set; }
    /// <summary>Share of the note starts that fall on the found grid (1 = all).</summary>
    public double TempoFit { get; set; }
    /// <summary>Where the music starts repeating, in bars (null = no loop found or not cut).</summary>
    public double? LoopBars { get; set; }
    public double? LoopStartBars { get; set; }
    public int NotesFound { get; set; }
    public List<GameChannelReport> Channels { get; set; } = new();
    public MidiImportReport? Placement { get; set; }
    public List<string> Warnings { get; set; } = new();

    public string Summary()
    {
        var c = CultureInfo.InvariantCulture;
        string tempo = $"{Bpm.ToString("0.#", c)} bpm" + (FramesPerRow is double fpr ? $" (speed {fpr.ToString("0.##", c)} frames per row)" : "");
        string loop = LoopBars is double lb ? $", loops after {lb.ToString("0.#", c)} bars" : "";
        return $"{Format} '{(Title.Length > 0 ? Title : Game)}': {tempo}{loop}; " + (Placement?.Summary() ?? $"{NotesFound} notes");
    }
}

/// <summary>
/// Opens game music files (NSF, SPC, VGM / VGZ) as songs: the file's own program or register log is played, the chip's
/// channels are followed to find the notes, a tempo grid is laid over them and the result is placed on a console like a
/// MIDI file would be (by default the console of the file's chip, with every chip channel on its own channel).
/// </summary>
public static class GameMusicImport
{
    public static readonly string[] Extensions = { ".nsf", ".spc", ".vgm", ".vgz" };
    public const double MaxSeconds = 600, DefaultSeconds = 150;

    public static bool Handles(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>What a file is, without playing it: format, names, number of songs and the console of its chip.</summary>
    public static GameMusicInfo Probe(byte[] data)
    {
        if (Starts(data, "NESM\u001A"))
        {
            var n = NsfFile.Read(data);
            return new GameMusicInfo("NSF", n.Title, n.Title, n.Artist, n.Songs, Math.Clamp(n.StartSong, 1, Math.Max(1, n.Songs)), (n.Expansion & 1) != 0 ? "vrc6" : "nes");
        }
        if (Starts(data, "SNES-SPC700"))
        {
            var s = SpcFile.Read(data);
            return new GameMusicInfo("SPC", s.Title, s.Game, s.Artist, 1, 1, "snes");
        }
        if (Starts(data, "Vgm ") || (data.Length > 2 && data[0] == 0x1F && data[1] == 0x8B))
        {
            var v = VgmFile.Read(data);
            string con = v.Ym2612Clock > 0 ? "genesis" : v.Ym2151Clock > 0 ? "x68000" : v.NesClock > 0 ? "nes" : "sms";
            return new GameMusicInfo("VGM", v.Title, v.Game, v.Author, 1, 1, con);
        }
        throw new InvalidDataException("Not a game music file this studio reads: NSF (NES), SPC (SNES) and VGM / VGZ (Genesis, Master System, arcade, NES) are supported");
    }

    public static Song Import(string path, GameMusicOptions? options, out GameMusicReport report)
    {
        var info = new FileInfo(path);
        if (info.Exists && info.Length > 64L << 20) throw new InvalidDataException("The file is larger than 64 MB; game music files are much smaller");
        return Import(File.ReadAllBytes(path), Path.GetFileNameWithoutExtension(path), options, out report);
    }

    public static Song Import(byte[] data, string fileName, GameMusicOptions? options, out GameMusicReport report)
    {
        options ??= new GameMusicOptions();
        if (options.Seconds < 0 || options.Seconds > MaxSeconds) throw new ArgumentException($"seconds must be 0 (automatic) .. {MaxSeconds}");
        if (options.Bpm != 0 && (options.Bpm < 20 || options.Bpm > 999)) throw new ArgumentException("bpm must be 20..999 (or 0 = detect)");
        var rep = report = new GameMusicReport();
        NoteTracker tracker;
        string console;
        double? frameRate = null;

        if (Starts(data, "NESM\u001A"))
        {
            var nsf = NsfFile.Read(data);
            rep.Format = "NSF"; rep.Title = nsf.Title; rep.Game = nsf.Title; rep.Artist = nsf.Artist; rep.Tracks = nsf.Songs;
            int track = options.Track > 0 ? options.Track : Math.Max(1, nsf.StartSong);
            if (track > nsf.Songs) throw new ArgumentException($"track {track} does not exist: the file holds {nsf.Songs} songs");
            rep.Track = track;
            bool vrc6 = (nsf.Expansion & 1) != 0;
            var chips = new List<string> { "2A03" };
            foreach (var (bit, chip) in new[] { (1, "VRC6"), (2, "VRC7"), (4, "FDS"), (8, "MMC5"), (16, "Namco 163"), (32, "Sunsoft 5B") })
                if ((nsf.Expansion & bit) != 0)
                {
                    chips.Add(chip);
                    if (bit != 1) rep.Warnings.Add($"the {chip} expansion sound chip is not converted; only the NES's own channels{(vrc6 ? " and the VRC6" : "")} are");
                }
            rep.Chips = string.Join(" + ", chips);
            var player = new NsfPlayer(nsf, track - 1);
            double secs = options.Seconds > 0 ? options.Seconds : DefaultSeconds;
            var writes = player.Run(secs);
            if (player.Problem != null) rep.Warnings.Add(player.Problem);
            frameRate = player.FrameRate;
            var res = NesApu.Decode(writes, player.FrameRate, nsf.IsPal ? NesApu.PalClock : NesApu.NtscClock, secs, vrc6);
            tracker = res.Tracker;
            console = res.UsedVrc6 ? "vrc6" : "nes";
            rep.SecondsPlayed = secs;
            if (res.DpcmSamples > 0) rep.Warnings.Add($"{res.DpcmSamples} DPCM samples became drum keys in the order they first play (kick, snare, hat, ...): check by ear");
        }
        else if (Starts(data, "SNES-SPC700"))
        {
            var spc = SpcFile.Read(data);
            rep.Format = "SPC"; rep.Chips = "SPC700 + S-DSP"; rep.Title = spc.Title; rep.Game = spc.Game; rep.Artist = spc.Artist; rep.Track = 1;
            double secs = options.Seconds > 0 ? options.Seconds
                        : spc.LengthSeconds is int ls and > 0 ? Math.Min(MaxSeconds, ls + (spc.FadeMs ?? 0) / 1000.0) : DefaultSeconds;
            var player = new SpcPlayer(spc);
            var writes = player.Run(secs);
            if (player.Problem != null) rep.Warnings.Add(player.Problem);
            var res = SpcDecoder.Decode(writes, player.InitialDsp, player.Ram, secs);
            rep.Warnings.AddRange(res.Warnings);
            tracker = res.Tracker;
            console = "snes";
            rep.SecondsPlayed = secs;
        }
        else if (Starts(data, "Vgm ") || (data.Length > 2 && data[0] == 0x1F && data[1] == 0x8B))
        {
            var vgm = VgmFile.Read(data);
            var chips = new List<string>();
            if (vgm.Ym2612Clock > 0) chips.Add("YM2612");
            if (vgm.Sn76489Clock > 0) chips.Add("SN76489");
            if (vgm.Ym2151Clock > 0) chips.Add("YM2151");
            if (vgm.NesClock > 0) chips.Add("NES APU");
            chips.AddRange(vgm.OtherChips);
            if (vgm.Ym2612Clock == 0 && vgm.Sn76489Clock == 0 && vgm.Ym2151Clock == 0 && vgm.NesClock == 0)
                throw new InvalidDataException("This VGM uses none of the chips the importer reads (YM2612, SN76489, YM2151, NES APU)" + (vgm.OtherChips.Count > 0 ? ": it uses " + string.Join(", ", vgm.OtherChips) : ""));
            rep.Format = "VGM"; rep.Chips = string.Join(" + ", chips); rep.Title = vgm.Title; rep.Game = vgm.Game; rep.Artist = vgm.Author; rep.Track = 1;
            var res = VgmDecoder.Decode(vgm, options.Seconds > 0 ? options.Seconds : MaxSeconds);
            rep.Warnings.AddRange(res.Warnings);
            tracker = res.Tracker;
            console = res.Console;
            rep.SecondsPlayed = res.Seconds;
            if (vgm.Ym2151Clock > 0 && Consoles.Find("x68000") == null) console = Consoles.StudioId;
        }
        else throw new InvalidDataException("Not a game music file this studio reads: NSF (NES), SPC (SNES) and VGM / VGZ (Genesis, Master System, arcade, NES) are supported");

        var notes = tracker.Notes;
        rep.NotesFound = notes.Count;
        if (notes.Count == 0) rep.Warnings.Add("no notes were heard: the track may be silent, a sound effect, or need a different track number");

        // ---- cut a long silence (the song ended, or a jingle that does not loop)
        var sorted = notes.OrderBy(n => n.Start).ToList();
        double reach = sorted.Count > 0 ? sorted[0].End : 0;
        for (int i = 1; i < sorted.Count; i++)
        {
            if (sorted[i].Start - reach > 4) { double cut = sorted[i].Start; notes.RemoveAll(n => n.Start >= cut); break; }
            reach = Math.Max(reach, sorted[i].End);
        }

        // ---- tempo
        var tempo = TempoFinder.Guess(notes.Select(n => n.Start));
        if (options.Bpm > 0)
        {
            double row = 60 / options.Bpm / 4;
            tempo = tempo with { Bpm = options.Bpm, RowSeconds = row, RowsPerBeat = 4 };
        }
        rep.Bpm = Math.Round(tempo.Bpm, 2); rep.RowSeconds = tempo.RowSeconds; rep.RowsPerBeat = tempo.RowsPerBeat; rep.TempoFit = Math.Round(tempo.Fit, 3);
        if (frameRate is double fr && options.Bpm <= 0)
        {
            double frames = 60 / tempo.Bpm / 4 * fr; // frames per 16th note, the tracker "speed"
            if (Math.Abs(frames - Math.Round(frames)) < 0.06 || frames < 30) rep.FramesPerRow = Math.Round(frames, 2);
        }
        if (notes.Count > 20 && tempo.Fit < 0.8)
            rep.Warnings.Add($"the rhythm does not sit on one steady grid (only {tempo.Fit:P0} of the notes do): the tempo may change during the song or the notes swing; set the bpm yourself if it sounds off");

        // ---- one pass of a looping song
        const int ppq = 480;
        if (options.CutLoop && notes.Count > 0)
        {
            var loop = FindLoop(notes, tempo);
            if (loop is var (startBeat, lengthBeats))
            {
                double endBeat = startBeat + lengthBeats;
                notes.RemoveAll(n => tempo.BeatOf(n.Start) >= endBeat - 0.01);
                foreach (var n in notes) if (tempo.BeatOf(n.End) > endBeat) n.End = n.Start + (endBeat - tempo.BeatOf(n.Start)) * tempo.RowSeconds * tempo.RowsPerBeat;
                rep.LoopBars = Math.Round(lengthBeats / 4.0, 2);
                rep.LoopStartBars = Math.Round(startBeat / 4.0, 2);
            }
        }

        // ---- balance: the loudest notes near full velocity
        var mel = notes.Where(n => !tracker.Parts[n.Part].Drums).Select(n => n.Velocity).OrderBy(v => v).ToList();
        if (mel.Count > 0)
        {
            int p90 = mel[(int)(mel.Count * 0.9)];
            if (p90 is > 0 and < 100)
            {
                double k = 110.0 / p90;
                foreach (var n in notes) if (!tracker.Parts[n.Part].Drums) n.Velocity = Math.Clamp((int)Math.Round(n.Velocity * k), 1, 127);
            }
        }

        // ---- as a MIDI file: one track per chip channel, named like the console's channels, drums on channel 10
        var midiNotes = new List<MidiNote>();
        var programs = new Dictionary<(int, int), int>();
        for (int pi = 0; pi < tracker.Parts.Count; pi++)
        {
            var part = tracker.Parts[pi];
            int ch = part.Drums ? 9 : (pi % 15 >= 9 ? pi % 15 + 1 : pi % 15);
            if (!part.Drums) programs[(pi, ch)] = part.Program;
            var mine = notes.Where(n => n.Part == pi).ToList();
            var r = new GameChannelReport { Name = part.Name, Drums = part.Drums, Notes = mine.Count };
            if (mine.Count > 0 && !part.Drums) { r.LowestNote = Music.NoteName(mine.Min(n => n.Pitch)); r.HighestNote = Music.NoteName(mine.Max(n => n.Pitch)); }
            rep.Channels.Add(r);
            foreach (var n in mine)
            {
                long tick = (long)Math.Round(Math.Max(0, tempo.BeatOf(n.Start)) * ppq);
                long end = (long)Math.Round(Math.Max(0, tempo.BeatOf(n.End)) * ppq);
                midiNotes.Add(new MidiNote { Tick = tick, Duration = Math.Max(1, end - tick), Channel = ch, Track = pi, Pitch = Math.Clamp(n.Pitch, 0, 127), Velocity = n.Velocity });
            }
        }
        var midi = MidiFile.FromNotes(ppq, midiNotes, tracker.Parts.Select(p => p.Name), (int)Math.Round(60_000_000 / tempo.Bpm), programs);

        string target = string.IsNullOrWhiteSpace(options.ConsoleId) ? console : options.ConsoleId!.Trim().ToLowerInvariant();
        if (Consoles.Find(target) == null) throw new ArgumentException($"Unknown console '{options.ConsoleId}'");
        rep.Console = target;
        string name = !string.IsNullOrWhiteSpace(options.Name) ? options.Name!.Trim()
                    : rep.Title.Length > 0 ? rep.Title : rep.Game.Length > 0 ? rep.Game : fileName;
        if (rep.Tracks > 1 && string.IsNullOrWhiteSpace(options.Name)) name += $" #{rep.Track}";
        var song = Midi.Import(midi, new MidiImportOptions { ConsoleId = target, StepsPerBeat = options.StepsPerBeat, Kit = options.Kit, Name = name }, out var placement);
        // the tempo warning of the MIDI importer does not apply: the tempo was found, not read
        placement.Warnings.RemoveAll(w => w.StartsWith("the file sets no tempo", StringComparison.Ordinal));
        rep.Placement = placement;
        song.Loop = rep.LoopBars != null;
        return song;
    }

    static bool Starts(byte[] d, string magic)
    {
        if (d.Length < magic.Length) return false;
        for (int i = 0; i < magic.Length; i++) if (d[i] != magic[i]) return false;
        return true;
    }

    /// <summary>
    /// The first place the music repeats itself to the end: (start beat, loop length in beats). Every beat gets a signature
    /// of the notes that start in it (channel, pitch, position); the shortest period P (at least 2 bars) and earliest start
    /// S where beat b equals beat b+P from S to the end - and at least one whole period repeats - is the loop.
    /// </summary>
    public static (double Start, double Length)? FindLoop(List<FoundNote> notes, TempoGuess tempo)
    {
        int beats = (int)Math.Ceiling(notes.Max(n => tempo.BeatOf(n.Start))) + 1;
        if (beats < 32) return null;
        var sig = new long[beats];
        var count = new int[beats];
        foreach (var n in notes)
        {
            long q = (long)Math.Round(tempo.BeatOf(n.Start) * 24); // 24ths of a beat, so rounding is the same in every pass
            int bi = (int)Math.Clamp(q / 24, 0, beats - 1);
            long pos = q - bi * 24L;
            long h = (n.Part * 131L + n.Pitch) * 31 + pos;
            sig[bi] += h * h % 1_000_003 + 7; // order-free sum of the notes of the beat
            count[bi]++;
        }
        // the last few beats may be cut off mid-way (playback stopped there): they need not match
        int lastFull = beats - 5;
        bool Same(int b, int p) => sig[b] == sig[b + p] && count[b] == count[b + p];
        for (int p = 8; 2 * p <= lastFull; p += 4)
            for (int s = 0; s + 2 * p <= lastFull + 1; s++)
            {
                // one whole period repeats from s ...
                bool ok = true;
                for (int b = s; b < s + p && ok; b++) ok = Same(b, p);
                if (!ok) continue;
                // ... and keeps repeating to the end
                for (int b = s + p; b + p <= lastFull && ok; b++) ok = Same(b, p);
                if (!ok) continue;
                int notesIn = 0;
                for (int b = s; b < s + p; b++) notesIn += count[b];
                if (notesIn < 8) break;
                // start the loop on a bar line where the music allows it
                int start = s;
                if (start % 4 != 0 && (start + 3) / 4 * 4 + 2 * p <= lastFull + 1) start = (start + 3) / 4 * 4;
                return (start, p);
            }
        return null;
    }
}
