using System.Diagnostics;
using ChipTuneStudio.App.Audio;
using ChipTuneStudio.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace ChipTuneStudio.App;

/// <summary>Renders the song through the chip emulation and plays the result.</summary>
public sealed class AudioPlayer
{
    const double Tail = 1.5;
    readonly Func<IWavePlayer> _createOutput;
    readonly object _gate = new();
    IWavePlayer? _output;
    LiveAudioBuffer? _source;
    long _session;

    public AudioPlayer() : this(() => new WasapiOut(AudioClientShareMode.Shared, true, 20)) { }
    internal AudioPlayer(Func<IWavePlayer> createOutput) => _createOutput = createOutput;

    public bool IsPlaying => CurrentStep.HasValue;
    public double? CurrentStep { get { lock (_gate) return _source?.CurrentStep; } }

    internal long Session { get { lock (_gate) return _session; } }

    internal bool TrySwapRendered(long session, float[] audio, Song song, int from, bool loop, int to)
    {
        lock (_gate)
            return session == _session && _source?.TrySwap(audio, song, from, loop, to) == true;
    }

    public void Play(Song song, ConsoleTemplate con, int fromStep, bool loop)
    {
        if (fromStep < 0 || fromStep >= song.LengthSteps) fromStep = 0;
        PlayRendered(Render(song, con, fromStep, loop), song, fromStep, loop);
    }

    /// <summary>The slow part of Play; safe to run on a worker thread with a song nobody else mutates (a clone).</summary>
    /// <param name="toStep">End of the range to play (exclusive); -1 = the end of the song.</param>
    public static float[] Render(Song song, ConsoleTemplate con, int fromStep, bool loop, int toStep = -1)
    {
        if (fromStep < 0 || fromStep >= song.LengthSteps) fromStep = 0;
        if (toStep <= fromStep || toStep > song.LengthSteps) toStep = -1;
        return Renderer.Render(song, con, fromStep, toStep, loop ? 0 : Tail);
    }

    /// <summary>Start playing audio produced by Render with the same arguments.</summary>
    public void PlayRendered(float[] audio, Song song, int fromStep, bool loop, int toStep = -1)
    {
        lock (_gate)
        {
            _session++;
            CloseOutput();
            if (audio.Length >= 2) Start(new LiveAudioBuffer(audio, song, fromStep, loop, toStep));
        }
    }

    /// <summary>Mix a short note into the running stream, or open a preview-only stream.</summary>
    public void Audition(Song song, ConsoleTemplate con, int channel, int pitch, int instrumentId, int volume = 15)
    {
        if ((uint)channel >= (uint)con.ChannelCount(song)) return;
        long session = Session;
        // Render just this note synchronously. Don't serialize the score, script or sample bank
        // per keystroke. Preserve the channel index for chip-specific voice factories.
        var ch = song.Channels[channel];
        var temp = new Song
        {
            ConsoleId = song.ConsoleId, Bpm = 120, StepsPerBeat = 4, LengthSteps = 4,
            Instruments = song.Instruments, EchoEnabled = song.EchoEnabled,
            Fx = song.Fx, Automation = song.Automation
        };
        for (int i = 0; i < channel; i++) temp.Channels.Add(new Channel { Muted = true });
        temp.Channels.Add(new Channel
        {
            Instrument = instrumentId, Volume = ch.Volume, Pan = ch.Pan, Role = ch.Role, Polyphony = ch.Polyphony,
            Eq = ch.Eq, Automation = ch.Automation, ReverbSend = ch.ReverbSend, DelaySend = ch.DelaySend, ChorusSend = ch.ChorusSend,
            Notes = [new Note { Length = 3, Pitch = pitch, Instrument = instrumentId, Volume = Math.Clamp(volume, 1, 15) }]
        });
        var samples = Renderer.Render(temp, con, 0, -1, 0.6);
        lock (_gate)
        {
            if (session != _session || _source?.TryPreview(samples) == true) return;
            CloseOutput();
            var source = new LiveAudioBuffer();
            source.TryPreview(samples);
            Start(source);
        }
    }

    void Start(LiveAudioBuffer source)
    {
        _output = _createOutput();
        _source = source;
        try
        {
            _output.PlaybackStopped += OnStopped;
            _output.Init(source);
            _output.Play();
        }
        catch
        {
            CloseOutput();
            throw;
        }
    }

    void OnStopped(object? sender, StoppedEventArgs e)
    {
        // With no SynchronizationContext this can run on the very thread Stop joins.
        _ = Task.Run(() =>
        {
            if (e.Exception != null) Trace.TraceWarning("Playback stopped: {0}", e.Exception.Message);
            lock (_gate)
                if (ReferenceEquals(sender, _output)) CloseOutput();
        });
    }

    public void Stop()
    {
        lock (_gate)
        {
            _session++;
            CloseOutput();
        }
    }

    void CloseOutput()
    {
        var output = _output;
        _source = null;
        _output = null;
        if (output == null) return;
        output.PlaybackStopped -= OnStopped;
        try { output.Stop(); } catch (Exception e) { Trace.TraceWarning("Stop: {0}", e.Message); }
        try { output.Dispose(); } catch (Exception e) { Trace.TraceWarning("Dispose: {0}", e.Message); }
    }
}
