#!/usr/bin/env dotnet
#:property PublishAot=false
#:project ../../src/ChipTuneStudio.Core/ChipTuneStudio.Core.csproj
#:package NAudio.Wasapi@2.2.1
#:include ../../src/ChipTuneStudio.App/Audio/LiveAudioBuffer.cs
#:include ../../src/ChipTuneStudio.App/AudioPlayer.cs
#:include ../../src/ChipTuneStudio.App/MainWindow.Live.cs
#:include TestWindow.cs

// dotnet run --file tests/LiveAudio/LiveAudio.cs -c AudioTest
using System.Runtime.InteropServices;
using ChipTuneStudio.App;
using ChipTuneStudio.App.Audio;
using ChipTuneStudio.Core;
using NAudio.Wave;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

static float[] Pull(IWaveProvider source, int frames)
{
    byte[] bytes = new byte[frames * 8 + 16];
    int n = source.Read(bytes, 8, frames * 8);
    Check(bytes.Take(8).All(b => b == 0) && bytes.TakeLast(8).All(b => b == 0), "read offset/count");
    return MemoryMarshal.Cast<byte, float>(bytes.AsSpan(8, n)).ToArray();
}

var song = new Song { Bpm = 150, StepsPerBeat = 4, LengthSteps = 32 };
var beat = new LiveAudioBuffer([.25f, -.25f, .5f, -.5f], song, 8, true, 16);
Check(Pull(beat, 3).SequenceEqual(new[] { .25f, -.25f, .5f, -.5f, .25f, -.25f }), "stereo wrap");
Check(Math.Abs(beat.CurrentStep!.Value - (8 + 1 / (song.StepSeconds * Renderer.SampleRate))) < 1e-8, "frame clock");
Check(beat.TryPreview([.125f, .25f, 1, -1]), "accept preview");
Check(Pull(beat, 3).SequenceEqual(new[] { .625f, -.25f, 1, -1, .5f, -.5f }), "preview over beat, clamp, expire");
Check(beat.CurrentStep == 8, "preview cannot reset or advance transport separately");

var track = new LiveAudioBuffer(new float[8820], song, 4, true, 5);
Pull(track, 1103);
var step = track.CurrentStep;
var slower = new Song { Bpm = 75, LengthSteps = 32 };
var ramp = Enumerable.Range(0, 8820).SelectMany(i => new[] { i / 10000f, -i / 10000f }).ToArray();
track.TryPreview([.125f, .125f]);
Check(track.TrySwap(ramp, slower, 4, true, 5), "live swap");
Check(track.CurrentStep == step, "tempo edit preserves fractional step");
var transition = Pull(track, 512);
Check(Math.Abs(transition[0] - .125f) < .005f, "fade from previous beat without fading preview");
Check(transition[^2] == ramp[2 * (2206 + 511)] && transition[^1] == -transition[^2], "new beat at mapped frame");
Check(!track.TrySwap([], song, 0, true, -1), "ignore empty render");
Pull(track, 8820 - 2206 - 512);
Check(track.CurrentStep == 4, "wrap to range start");

var once = new LiveAudioBuffer(new float[8826], song, -9, false, 1);
Pull(once, 4411);
Check(once.CurrentStep == 1, "tail clock held at range end");
Check(Pull(once, 9).Length == 4 && once.CurrentStep == null, "finite EOF");
Check(!once.TrySwap(ramp, slower, 0, true, 1), "cannot revive finished song");
var preview = new LiveAudioBuffer();
for (int i = 0; i < 9; i++) preview.TryPreview([.0625f, -.0625f]);
Check(preview.CurrentStep == null && Pull(preview, 2).SequenceEqual(new[] { .5f, -.5f }), "bounded standalone voices");
Check(Pull(preview, 1).Length == 0 && !preview.TryPreview([1f, 1f]), "retire drained stream");

var outputs = new List<TestOutput>();
var player = new AudioPlayer(() => { var o = new TestOutput(); outputs.Add(o); return o; });
var nes = Consoles.Get("nes");
var demo = ExampleSongs.Create(nes);
demo.Channels[0].Muted = true;
var instrument = demo.Channels[0].Instrument;
player.PlayRendered(new float[8820], song, 4, true, 5);
Pull(outputs[0].Source, 99);
var before = player.CurrentStep;
player.Audition(demo, nes, 0, 60, instrument);
Check(demo.Channels[0].Muted && outputs.Count == 1 && player.IsPlaying && before == player.CurrentStep, "audition reuses output without mutating song");
Check(Pull(outputs[0].Source, 1024).Any(s => s != 0), "real note over silent beat");
var late = outputs[0].CaptureStop();
player.Stop();
player.Stop();
Check(outputs[0].Disposals == 1 && !player.IsPlaying, "idempotent stop");
player.Audition(demo, nes, 0, 60, instrument);
late();
Check(!player.IsPlaying && player.CurrentStep == null, "standalone preview does not play transport");
outputs[1].CaptureStop()();
Check(SpinWait.SpinUntil(() => outputs[1].Disposals == 1, 3000), "natural completion releases device");
var bad = new TestOutput { FailInit = true };
try { new AudioPlayer(() => bad).PlayRendered([0, 0], song, 0, true); }
catch (IOException) { }
Check(bad.Disposals == 1, "release failed device");
var window = new MainWindow(player);
window.Begin();
window.Edit();
window.Edit();
Check(window.Prepared == 0, "wait for initial render");
window.Start();
await window.Drain();
Check(window.Prepared == 1 && window.Song.Channels[0].Muted, "pending edits coalesced and listening aids applied to clone");
Check(Pull(outputs[^1].Source, 2048).Any(s => s != 0), "replacement audible after initial render");
window.Begin();
window.Edit();
window.Begin();
window.Start();
await window.Drain();
Check(window.Prepared == 1, "restart discards pending edits");

using var entered = new ManualResetEventSlim();
using var release = new ManualResetEventSlim();
window.BlockRender(entered, release);
window.Edit();
Check(entered.Wait(5000), "render started on worker");
window.Mute = true;
for (int i = 0; i < 20; i++) window.Edit();
release.Set();
await window.Drain();
Check(window.Prepared == 3 && Pull(outputs[^1].Source, 2048).All(s => s == 0), "one follow-up; no stale audio even in crossfade");
entered.Reset();
release.Reset();
window.Mute = false;
window.Edit();
Check(entered.Wait(5000), "second render started");
window.Begin();
window.Start();
release.Set();
await window.Drain();
Check(Pull(outputs[^1].Source, 2048).All(s => s == 0), "late result cannot touch restarted transport");
entered.Reset();
release.Reset();
var delayed = Task.Run(() => player.Audition(demo, new ConsoleTemplate
{
    Channels = nes.Channels,
    VoiceFactory = (c, sr) =>
    {
        entered.Set();
        if (!release.Wait(5000)) throw new TimeoutException();
        return nes.CreateVoice(c, sr);
    }
}, 0, 60, instrument));
Check(entered.Wait(5000), "audition in progress");
var previousSession = player.Session;
player.Stop();
player.PlayRendered(new float[8820], song, 4, true, 5);
release.Set();
await delayed;
Check(!player.TrySwapRendered(previousSession, ramp, slower, 4, true, 5), "old session rejected");
Check(Pull(outputs[^1].Source, 2048).All(s => s == 0), "old audition cannot bleed into restart");
player.Stop();
if (args.Contains("--wasapi"))
{
    var device = new AudioPlayer();
    try
    {
        device.PlayRendered(new float[88200], song, 0, true, 10);
        Check(SpinWait.SpinUntil(() => device.CurrentStep > 0, 3000), "WASAPI consumed frames");
        var position = device.CurrentStep;
        Check(device.TrySwapRendered(device.Session, new float[88200], song, 0, true, 10), "WASAPI swap");
        Check(SpinWait.SpinUntil(() => device.CurrentStep > position, 3000), "WASAPI kept reading");
        Console.WriteLine("Silent WASAPI checks passed");
    }
    finally { device.Stop(); }
}
Console.WriteLine("Live audio checks passed");

sealed class TestOutput : IWavePlayer
{
    public bool FailInit;
    public int Disposals;
    public event EventHandler<StoppedEventArgs>? PlaybackStopped;
    public IWaveProvider Source { get; private set; } = null!;
    public WaveFormat OutputWaveFormat => Source.WaveFormat;
    public float Volume { get; set; }
    public PlaybackState PlaybackState { get; private set; }
    public void Init(IWaveProvider source) => Source = FailInit ? throw new IOException() : source;
    public void Play() => PlaybackState = PlaybackState.Playing;
    public void Stop() => PlaybackState = PlaybackState.Stopped;
    public void Pause() => throw new NotSupportedException();
    public void Dispose() => Interlocked.Increment(ref Disposals);
    public Action CaptureStop()
    {
        var stopped = PlaybackStopped!;
        return () => stopped(this, new StoppedEventArgs());
    }
}