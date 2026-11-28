using System.Globalization;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.Cli;

/// <summary>
/// 'probe': play one note of each studio instrument on its own and measure it (peak, loudness, how long it rings,
/// brightness). Used to check and balance instrument presets without listening.
/// </summary>
static class Probe
{
    public sealed record Result(string Name, int Pitch, double Peak, double Rms, double RingSeconds, double Brightness, bool Stereo);

    /// <summary>Render one note of an instrument of the studio console and measure it.</summary>
    public static Result Measure(Instrument template, int? pitch = null, int lengthSteps = 4, float[]? keep = null) =>
        Measure(template, pitch, lengthSteps, out _);

    public static Result Measure(Instrument template, int? pitch, int lengthSteps, out float[] audio) =>
        Measure(Consoles.Find(Consoles.StudioId)!, template, pitch, lengthSteps, out audio);

    /// <summary>Is an instrument made 'for' a channel kind usable on a channel of that kind ("opl2" on "opl2+opl4" ...)?</summary>
    public static bool KindOk(string? instFor, string kind) =>
        string.IsNullOrEmpty(instFor) || instFor == kind || kind.Split('+').Contains(instFor) || instFor.Split('+').Contains(kind);

    /// <summary>Render one note of an instrument on the first channel of the console that suits it and measure it.</summary>
    public static Result Measure(ConsoleTemplate con, Instrument template, int? pitch, int lengthSteps, out float[] audio)
    {
        var song = con.CreateSong();
        song.Bpm = 120; song.LengthSteps = Math.Max(16, lengthSteps); song.Loop = false; song.EchoEnabled = false;
        var inst = song.FindInstrument(template.Name) ?? throw new ArgumentException($"no {con.Id} instrument '{template.Name}'");
        int p = pitch ?? inst.DefaultNote ?? 60;
        int at = Array.FindIndex(con.Channels, s => s.Kind == inst.For);
        if (at < 0) at = Array.FindIndex(con.Channels, s => KindOk(inst.For, s.Kind));
        if (at < 0) at = 0;
        p = Math.Clamp(p, con.Channels[at].MinNote, con.Channels[at].MaxNote);
        var ch = song.Channels[at];
        ch.Pan = 0; ch.Instrument = inst.Id;
        ch.Notes.Add(new Note { Step = 0, Length = lengthSteps, Pitch = p, Volume = 15 });
        audio = Renderer.Render(song, con, 0, -1, 4.0);

        int frames = audio.Length / 2;
        double peak = 0, sum = 0;
        int last = 0, crossings = 0, win = Math.Min(frames, Renderer.SampleRate / 4);
        bool stereo = false;
        double prev = 0;
        for (int i = 0; i < frames; i++)
        {
            double l = audio[2 * i], r = audio[2 * i + 1], m = (l + r) * 0.5, a = Math.Max(Math.Abs(l), Math.Abs(r));
            if (a > peak) peak = a;
            if (Math.Abs(l - r) > 1e-5) stereo = true;
            if (i < win)
            {
                sum += m * m;
                if ((m >= 0) != (prev >= 0)) crossings++;
                prev = m;
            }
        }
        double floor = peak * 0.001; // -60 dB below the peak
        for (int i = frames - 1; i >= 0; i--)
            if (Math.Max(Math.Abs(audio[2 * i]), Math.Abs(audio[2 * i + 1])) > floor) { last = i; break; }
        return new Result(inst.Name, p, peak, Math.Sqrt(sum / Math.Max(1, win)), (double)last / Renderer.SampleRate,
            crossings * 0.5 * Renderer.SampleRate / Math.Max(1, win), stereo);
    }

    public static int Run(List<string> pos, Dictionary<string, string> opts)
    {
        opts.TryGetValue("--console", out var conId);
        var con = Consoles.Get(conId ?? Consoles.StudioId);
        string filter = pos.Count > 0 ? pos[0] : "";
        opts.TryGetValue("--out", out var outDir);
        if (outDir != null) Directory.CreateDirectory(outDir);
        int count = 0;
        Console.WriteLine("id   instrument            note   peak    rms   ring s  bright Hz  stereo");
        foreach (var inst in con.CreateSong().Instruments)
        {
            if (filter.Length > 0 && inst.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
            var r = Measure(con, inst, null, 4, out var audio);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{inst.Id,-4} {inst.Name,-21} {r.Pitch,4}  {r.Peak:0.000}  {r.Rms:0.000}  {r.RingSeconds,6:0.00}  {r.Brightness,9:0}  {(r.Stereo ? "yes" : "no")}"));
            if (outDir != null)
            {
                string file = string.Concat(inst.Name.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
                WavWriter.Write(Path.Combine(outDir, $"{inst.Id:000}_{file}.wav"), audio, Renderer.SampleRate);
            }
            count++;
        }
        if (count == 0) { Console.Error.WriteLine($"error: no instrument matches '{filter}'"); return 2; }
        return 0;
    }
}
