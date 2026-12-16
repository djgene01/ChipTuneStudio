#:property TargetFramework=net10.0-windows
#:property PublishAot=false
#:project ../src/ChipTuneStudio.App/ChipTuneStudio.App.csproj

// Run on Windows: dotnet run --file tests/AudioExportLoop.cs
using ChipTuneStudio.App.Audio;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    Console.WriteLine("PASS: " + message);
}

static void Reject<T>(Action action, string message) where T : Exception
{
    try { action(); }
    catch (T) { Console.WriteLine("PASS: " + message); return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}: {message}");
}

var con = Consoles.Get(Consoles.StudioId);
var song = con.CreateSong("Loop export");
song.LengthSteps = 24;
song.Bpm = 137; // fractional samples per step
const int from = 5, to = 12;
var lead = song.Channels[0];
lead.Notes.Add(new Note { Step = 2, Length = 5, Pitch = 48, Volume = 15 });
lead.Notes.Add(new Note { Step = from, Length = 3, Pitch = 67, Volume = 12 });
lead.Notes.Add(new Note { Step = to - 1, Length = 5, Pitch = 72, Volume = 14 });
lead.Notes.Add(new Note { Step = to, Length = 2, Pitch = 60, Volume = 15 });
lead.Automation = [new() { Param = "volume", Points = { new() { Step = 0, Value = 0.1 }, new() { Step = 10, Value = 1 } } }];
song.Channels[1].Notes.Add(new Note { Step = from, Length = 4, Pitch = 44, Volume = 15 });
BarOps.ApplySolo(song, [0]);
var before = ProjectIO.ToJson(song);
var dir = Directory.CreateTempSubdirectory("AudioExportLoop-");
try
{
    string wav = Path.Combine(dir.FullName, "loop.wav");
    AudioExport.Export(song, con, wav, "wav");
    Check(File.ReadAllBytes(wav).SequenceEqual(WavWriter.ToBytes(Renderer.Render(song, con, 0, -1, 1.5), Renderer.SampleRate)),
        "ordinary export retains the full song and default tail");
    AudioExport.Export(song, con, wav, "wav", loops: 2, tailSeconds: 0.25);
    Check(File.ReadAllBytes(wav).SequenceEqual(WavWriter.ToBytes(Renderer.RenderLoops(song, con, 2, 0.25), Renderer.SampleRate)),
        "ordinary export retains repeats and explicit tail");

    var playback = Renderer.Render(song, con, from, to, 0);
    var expected = WavWriter.ToBytes(playback, Renderer.SampleRate);
    var info = AudioExport.ExportLoop(song, con, wav, "wav", from, to);
    Check(playback.Any(x => x != 0) && File.ReadAllBytes(wav).SequenceEqual(expected),
        "WAV equals playback of [5,12) byte for byte, with no tail");
    Check(info.Path == wav && info.Format == "wav" && info.Bytes == expected.Length && info.Analysis != null &&
          info.Seconds == Math.Round(playback.Length / 2.0 / Renderer.SampleRate, 2), "loop metadata describes only the range");
    foreach (var (start, end) in new[] { (-1, 5), (5, 5), (12, 5), (0, -1), (0, song.LengthSteps + 1) })
        Reject<ArgumentOutOfRangeException>(() => AudioExport.ExportLoop(song, con, wav, "wav", start, end),
            $"reject [{start},{end}) instead of silently clamping");
    Reject<ArgumentException>(() => AudioExport.ExportLoop(song, con, wav, "mp3", from, to), "reject mismatched extension");
    Reject<ArgumentException>(() => AudioExport.ExportLoop(song, con, Path.ChangeExtension(wav, "mid"), "mid", from, to), "reject MIDI loop");
    Reject<ArgumentException>(() => AudioExport.ExportLoop(song, con, wav, "ogg", from, to), "reject unknown format");
    using (File.Open(wav, FileMode.Open, FileAccess.Read, FileShare.None))
        Reject<IOException>(() => AudioExport.ExportLoop(song, con, wav, "wav", from, to), "reject unwritable destination");
    Check(File.ReadAllBytes(wav).SequenceEqual(expected), "errors leave an existing file intact");

    string mp3 = Path.ChangeExtension(wav, "mp3");
    if (Mp3Encoder.IsAvailable(out _))
    {
        var encoded = AudioExport.ExportLoop(song, con, mp3, "MP3", from, to);
        string reference = Path.Combine(dir.FullName, "reference.mp3");
        Mp3Encoder.Encode(playback, Renderer.SampleRate, reference);
        Check(encoded.Format == "mp3" && encoded.Seconds == info.Seconds && encoded.Bytes == new FileInfo(mp3).Length &&
              File.ReadAllBytes(mp3).SequenceEqual(File.ReadAllBytes(reference)), "MP3 matches encoding the same playback buffer");
    }
    else
    {
        Reject<InvalidOperationException>(() => AudioExport.ExportLoop(song, con, mp3, "mp3", from, to), "report missing MP3 encoder");
        Check(!File.Exists(mp3), "missing encoder leaves no output");
    }

    var longSong = ProjectIO.Clone(song);
    longSong.LengthSteps = 32768;
    longSong.Bpm = 120;
    Reject<ArgumentException>(() => AudioExport.ExportLoop(longSong, con, wav, "wav", 0, longSong.LengthSteps), "reject overlong loop");
    AudioExport.ExportLoop(longSong, con, wav, "wav", longSong.LengthSteps - 1, longSong.LengthSteps);
    Check(File.ReadAllBytes(wav).SequenceEqual(WavWriter.ToBytes(Renderer.Render(longSong, con, longSong.LengthSteps - 1, longSong.LengthSteps, 0), Renderer.SampleRate)),
        "one final silent step is valid even when the whole song exceeds the export limit");
    Check(ProjectIO.ToJson(song) == before, "export preserves the prepared song");
}
finally { dir.Delete(recursive: true); }