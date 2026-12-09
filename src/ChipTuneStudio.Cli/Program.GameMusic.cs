using System.Globalization;
using ChipTuneStudio.Core;
using ChipTuneStudio.Core.GameMusic;

namespace ChipTuneStudio.Cli;

// 'gamemusic': open an NSF / SPC / VGM / VGZ file as a project (notes, tempo and loop found by playing it).
public static partial class Program
{
    static int CmdGameMusic(string[] args)
    {
        const string usage = "usage: chiptune-cli gamemusic <in.nsf|.spc|.vgm|.vgz> <out.chiptune.json> [--console id] [--track n] [--seconds s] [--bpm n] [--loops keep|cut] [--steps-per-beat n] [--kit default|808|909]";
        var (pos, opts) = Split(args, "--console", "--track", "--seconds", "--bpm", "--loops", "--steps-per-beat", "--kit");
        if (pos.Count != 2) throw new CliException(usage);
        if (!File.Exists(pos[0])) throw new CliException($"File not found: {pos[0]}");
        var o = new GameMusicOptions();
        if (opts.TryGetValue("--console", out var id))
        {
            if (Consoles.Find(id) == null) throw new CliException($"Unknown console '{id}'. Valid ids: {string.Join(", ", Consoles.All.Select(c => c.Id))}");
            o.ConsoleId = id;
        }
        int Int(string key, int min, int max)
        {
            string v = opts[key];
            return int.TryParse(v, out int n) && n >= min && n <= max ? n : throw new CliException($"{key} expects a whole number {min}..{max}, got '{v}'");
        }
        double Num(string key, double min, double max)
        {
            string v = opts[key];
            return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && n >= min && n <= max ? n : throw new CliException($"{key} expects a number {min}..{max}, got '{v}'");
        }
        if (opts.ContainsKey("--track")) o.Track = Int("--track", 1, 256);
        if (opts.ContainsKey("--seconds")) o.Seconds = Num("--seconds", 1, GameMusicImport.MaxSeconds);
        if (opts.ContainsKey("--bpm")) o.Bpm = Num("--bpm", 20, 999);
        if (opts.ContainsKey("--steps-per-beat")) o.StepsPerBeat = Int("--steps-per-beat", 1, 48);
        if (opts.TryGetValue("--loops", out var loops))
            o.CutLoop = loops switch { "cut" => true, "keep" => false, _ => throw new CliException($"--loops expects keep or cut, got '{loops}'") };
        if (opts.TryGetValue("--kit", out var kit)) o.Kit = kit;

        Song song;
        GameMusicReport rep;
        try { song = GameMusicImport.Import(pos[0], o, out rep); }
        catch (Exception e) when (e is InvalidDataException or ArgumentException) { throw new CliException(e.Message); }
        if (ProjectIO.FindProblem(song) is { } problem) throw new CliException("The imported song is not valid: " + problem);
        WriteText(pos[1], ProjectIO.ToJson(song));
        var c = CultureInfo.InvariantCulture;
        Console.WriteLine($"Imported '{song.Name}' for {rep.Console} -> {Path.GetFullPath(pos[1])}");
        Console.WriteLine($"  {rep.Summary()}");
        Console.WriteLine($"  file: {rep.Format}, chips {rep.Chips}" + (rep.Tracks > 1 ? $", track {rep.Track} of {rep.Tracks}" : "") +
                          (rep.Game.Length > 0 && rep.Game != rep.Title ? $", game '{rep.Game}'" : "") + (rep.Artist.Length > 0 ? $", by {rep.Artist}" : ""));
        Console.WriteLine(string.Create(c, $"  tempo: {rep.Bpm:0.##} bpm, a row is {rep.RowSeconds * 1000:0.#} ms ({rep.RowsPerBeat} per beat)") +
                          (rep.FramesPerRow is double f ? string.Create(c, $", speed {f:0.##} frames per row") : "") +
                          string.Create(c, $", {rep.TempoFit:P0} of the notes on the grid; {song.StepsPerBeat} steps per beat, {song.LengthSteps} steps") +
                          (rep.LoopBars is double lb ? string.Create(c, $"; loops after {lb:0.##} bars") : ""));
        foreach (var ch in rep.Channels)
            Console.WriteLine($"  {ch.Name}: {ch.Notes} {(ch.Drums ? "drum hits" : "notes")}" + (ch.LowestNote != null ? $" ({ch.LowestNote}..{ch.HighestNote})" : ""));
        foreach (string w in rep.Warnings.Concat(rep.Placement?.Warnings ?? new())) Console.Error.WriteLine("warning: " + w);
        return 0;
    }
}
