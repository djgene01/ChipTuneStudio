using System.Globalization;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.Cli;

// 'midi': import a Standard MIDI File as a project, or export a project's notes as one.
public static partial class Program
{
    static int CmdMidi(string[] args)
    {
        const string usage = "usage: chiptune-cli midi <in.mid> <out.chiptune.json> [--console id] [--steps-per-beat n] [--kit default|808|909]  |  chiptune-cli midi --export <project.chiptune.json> <out.mid>";
        if (args.Length >= 2 && args[1] == "--export")
        {
            if (args.Length != 4) throw new CliException(usage);
            var (song, con) = LoadProject(args[2], warn: false);
            var bytes = Midi.Export(song, con, out var rep);
            EnsureDir(args[3]);
            File.WriteAllBytes(args[3], bytes);
            Console.WriteLine($"Wrote '{song.Name}' ({con.Id}) -> {Path.GetFullPath(args[3])}: {rep.Tracks} tracks, {rep.Notes} notes ({rep.DrumNotes} drum hits), {rep.Bytes} bytes");
            foreach (string t in rep.TrackSummary) Console.WriteLine("  " + t);
            return 0;
        }

        var (pos, opts) = Split(args, "--console", "--steps-per-beat", "--kit");
        if (pos.Count != 2) throw new CliException(usage);
        if (!File.Exists(pos[0])) throw new CliException($"MIDI file not found: {pos[0]}");
        var o = new MidiImportOptions();
        if (opts.TryGetValue("--console", out var id))
        {
            if (Consoles.Find(id) == null) throw new CliException($"Unknown console '{id}'. Valid ids: {string.Join(", ", Consoles.All.Select(c => c.Id))}");
            o.ConsoleId = id;
        }
        if (opts.TryGetValue("--steps-per-beat", out var s))
        {
            if (!int.TryParse(s, out int n) || n < 1 || n > 48) throw new CliException($"--steps-per-beat expects a whole number 1..48, got '{s}'");
            o.StepsPerBeat = n;
        }
        if (opts.TryGetValue("--kit", out var kit)) o.Kit = kit;
        o.Name = Path.GetFileNameWithoutExtension(pos[0]);

        var imported = Midi.Import(MidiFile.Load(pos[0]), o, out var report);
        if (ProjectIO.FindProblem(imported) is { } problem) throw new CliException("The imported song is not valid: " + problem);
        WriteText(pos[1], ProjectIO.ToJson(imported));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Imported '{imported.Name}' for {report.Console} -> {Path.GetFullPath(pos[1])}: {report.Summary()}; {report.Bpm:0.##} bpm, {report.StepsPerBeat} steps per beat, {report.LengthSteps} steps"));
        foreach (var p in report.Parts)
            Console.WriteLine($"  track {p.Track}{(p.TrackName.Length > 0 ? $" '{p.TrackName}'" : "")} ch {p.MidiChannel}" +
                              (p.Program is int pr ? $" program {pr} ({Midi.Families[pr / 8]})" : " (drums)") + $": {p.Notes} notes -> " +
                              (p.Channel == null ? "left out" : $"{p.Channel} / {p.Instrument}, {p.Imported} imported") +
                              (p.Dropped > 0 ? $", {p.Dropped} dropped" : "") + (p.Shifted > 0 ? $", {p.Shifted} octave-shifted" : "") + (p.Note != null ? $" ({p.Note})" : ""));
        foreach (string w in report.Warnings) Console.Error.WriteLine("warning: " + w);
        return 0;
    }
}
