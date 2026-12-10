using System.Globalization;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.Cli;

// 'mml': import a Music Macro Language (.mml) file as a project, or export a project as readable MML.
public static partial class Program
{
    static int CmdMml(string[] args)
    {
        const string usage = "usage: chiptune-cli mml <in.mml> <out.chiptune.json> [--console id] [--bpm n] [--steps-per-beat n]  |  chiptune-cli mml --export <project.chiptune.json> <out.mml> [--channel n]";
        if (args.Length >= 2 && args[1] == "--export")
        {
            var (epos, eopts) = Split(args.Skip(1).ToArray(), "--channel");
            if (epos.Count != 2) throw new CliException(usage);
            var (song, con) = LoadProject(epos[0], warn: false);
            int? ch = null;
            if (eopts.TryGetValue("--channel", out var cs))
            {
                if (!int.TryParse(cs, out int ci) || ci < 0 || ci >= song.Channels.Count)
                    throw new CliException($"--channel must be 0..{song.Channels.Count - 1}, got '{cs}'");
                ch = ci;
            }
            string mml = Mml.Export(song, con, ch);
            WriteText(epos[1], mml);
            Console.WriteLine($"Exported '{song.Name}' ({con.Id}) -> {Path.GetFullPath(epos[1])} ({mml.Length} chars)");
            return 0;
        }

        var (pos, opts) = Split(args, "--console", "--bpm", "--steps-per-beat");
        if (pos.Count != 2) throw new CliException(usage);
        if (!File.Exists(pos[0])) throw new CliException($"MML file not found: {pos[0]}");
        var o = new MmlImportOptions { Name = Path.GetFileNameWithoutExtension(pos[0]) };
        if (opts.TryGetValue("--console", out var id))
        {
            if (Consoles.Find(id) == null) throw new CliException($"Unknown console '{id}'. Valid ids: {string.Join(", ", Consoles.All.Select(c => c.Id))}");
            o.ConsoleId = id;
        }
        if (opts.TryGetValue("--bpm", out var b))
        {
            if (!double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out double bpm) || bpm < 20 || bpm > 400)
                throw new CliException($"--bpm expects a number 20..400, got '{b}'");
            o.Bpm = bpm;
        }
        if (opts.TryGetValue("--steps-per-beat", out var s))
        {
            if (!int.TryParse(s, out int n) || n < 1 || n > 48) throw new CliException($"--steps-per-beat expects 1..48, got '{s}'");
            o.StepsPerBeat = n;
        }

        var imported = Mml.Parse(File.ReadAllText(pos[0]), o, out var report);
        if (ProjectIO.FindProblem(imported) is { } problem) throw new CliException("The imported song is not valid: " + problem);
        WriteText(pos[1], ProjectIO.ToJson(imported));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Imported '{imported.Name}' ({report.Console}) -> {Path.GetFullPath(pos[1])}: {report.NotesImported} notes on {report.ChannelsUsed} channel(s), {report.Bpm:0.##} bpm, {report.LengthSteps} steps"));
        foreach (string w in report.Warnings) Console.Error.WriteLine("warning: " + w);
        return 0;
    }
}
