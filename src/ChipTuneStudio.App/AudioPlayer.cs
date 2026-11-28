using System.Diagnostics;
using System.IO;
using System.Media;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App;

/// <summary>Renders the song through the chip emulation and plays the result.</summary>
public sealed class AudioPlayer
{
    const double Tail = 1.5;
    SoundPlayer? _player;
    MemoryStream? _stream;
    readonly Stopwatch _clock = new();
    double _stepSeconds;
    int _from, _steps;
    bool _loop;

    public bool IsPlaying { get; private set; }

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
        Stop();
        if (fromStep < 0 || fromStep >= song.LengthSteps) fromStep = 0;
        if (toStep <= fromStep || toStep > song.LengthSteps) toStep = song.LengthSteps;
        Start(audio, loop);
        _stepSeconds = song.StepSeconds;
        _from = fromStep;
        _steps = toStep - fromStep;
        _loop = loop;
    }

    /// <summary>Play a single note so the user can hear an instrument.</summary>
    public void Audition(Song song, ConsoleTemplate con, int channel, int pitch, int instrumentId, int volume = 15)
    {
        Stop();
        var temp = ProjectIO.Clone(song);
        foreach (var c in temp.Channels) c.Notes.Clear();
        temp.Bpm = 120; temp.StepsPerBeat = 4; temp.LengthSteps = 4;
        temp.Channels[channel].Muted = false;
        temp.Channels[channel].Notes.Add(new Note { Step = 0, Length = 3, Pitch = pitch, Instrument = instrumentId, Volume = Math.Clamp(volume, 1, 15) });
        Start(Renderer.Render(temp, con, 0, -1, 0.6), false);
        IsPlaying = false; // auditions do not move the playhead
    }

    void Start(float[] audio, bool loop)
    {
        _stream = new MemoryStream(WavWriter.ToBytes(audio, Renderer.SampleRate));
        _player = new SoundPlayer(_stream);
        _player.Load();
        if (loop) _player.PlayLooping(); else _player.Play();
        _clock.Restart();
        IsPlaying = true;
    }

    /// <summary>Current playback position in steps, or null when stopped.</summary>
    public double? CurrentStep
    {
        get
        {
            if (!IsPlaying) return null;
            double s = _clock.Elapsed.TotalSeconds / _stepSeconds;
            if (_loop) s %= _steps;
            else if (s >= _steps + Tail / _stepSeconds) { Stop(); return null; }
            return _from + Math.Min(s, _steps);
        }
    }

    public void Stop()
    {
        IsPlaying = false;
        try { _player?.Stop(); } catch { }
        _player?.Dispose();
        _stream?.Dispose();
        _player = null;
        _stream = null;
    }
}
