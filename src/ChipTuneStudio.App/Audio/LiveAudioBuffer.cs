using System.Runtime.InteropServices;
using ChipTuneStudio.Core;
using NAudio.Wave;

namespace ChipTuneStudio.App.Audio;

/// <summary>One output stream. All cursors count stereo frames, not samples or wall time.</summary>
internal sealed class LiveAudioBuffer : IWaveProvider
{
    readonly object _gate = new();
    readonly List<(float[] samples, int frame)> _voices = new(8);
    const int FadeFrames = 128;
    readonly float[] _fade = new float[2 * FadeFrames];
    int _fadeFrame = FadeFrames;
    float[] _audio = [];
    int _frame, _from, _to;
    double _framesPerStep;
    bool _loop, _ended;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Renderer.SampleRate, 2);

    public LiveAudioBuffer() { }

    public LiveAudioBuffer(float[] audio, Song song, int from, bool loop, int to)
        => SetTrack(audio, song, from, loop, to);

    void SetTrack(float[] audio, Song song, int from, bool loop, int to)
    {
        _audio = audio;
        _from = from >= 0 && from < song.LengthSteps ? from : 0;
        _to = to > _from && to <= song.LengthSteps ? to : song.LengthSteps;
        _framesPerStep = song.StepSeconds * Renderer.SampleRate;
        _loop = loop;
    }

    public bool TrySwap(float[] audio, Song song, int from, bool loop, int to)
    {
        if (audio.Length < 2 || audio.Length % 2 != 0) return false;
        lock (_gate)
        {
            if (_frame >= _audio.Length / 2) return false;
            // Map at publication, not when rendering began. Carry elapsed release time
            // separately so editing a non-looping song's tail cannot prolong it.
            int body = (int)Math.Round((_to - _from) * _framesPerStep);
            int tail = Math.Max(0, _frame - body);
            double step = tail > 0 ? _to : _from + _frame / _framesPerStep;

            // Save only a few ms of the old track. No old song or preview is retained in the fade.
            Span<float> next = stackalloc float[2 * FadeFrames];
            int n = ReadTrack(next);
            next[..(n * 2)].CopyTo(_fade);
            _fade.AsSpan(n * 2).Clear();
            _fadeFrame = 0;
            SetTrack(audio, song, from, loop, to);
            long mapped = (long)Math.Round(Math.Max(0, step - _from) * _framesPerStep) + tail;
            int frames = audio.Length / 2;
            _frame = (int)(loop ? mapped % frames : Math.Min(mapped, frames));
            return true;
        }
    }

    public double? CurrentStep
    {
        get
        {
            lock (_gate)
                return _frame < _audio.Length / 2 ? Math.Min(_to, _from + _frame / _framesPerStep) : null;
        }
    }

    public bool TryPreview(float[] samples)
    {
        lock (_gate)
        {
            if (_ended) return false;
            if (_voices.Count == _voices.Capacity) _voices.RemoveAt(0);
            _voices.Add((samples, 0));
            return true;
        }
    }

    int ReadTrack(Span<float> output)
    {
        int written = 0;
        while (written < output.Length / 2 && _frame < _audio.Length / 2)
        {
            int n = Math.Min(output.Length / 2 - written, _audio.Length / 2 - _frame);
            _audio.AsSpan(_frame * 2, n * 2).CopyTo(output[(written * 2)..]);
            written += n;
            _frame += n;
            if (_loop && _frame == _audio.Length / 2) _frame = 0;
        }
        for (int i = 0; i < written && _fadeFrame < FadeFrames; i++, _fadeFrame++)
        {
            float t = (float)_fadeFrame / FadeFrames;
            for (int c = 0; c < 2; c++)
                output[2 * i + c] = float.Lerp(_fade[2 * _fadeFrame + c], output[2 * i + c], t);
        }
        return written;
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        int frames = count / WaveFormat.BlockAlign;
        if (frames == 0) return 0;
        var output = MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, frames * WaveFormat.BlockAlign));
        lock (_gate)
        {
            int written = ReadTrack(output);

            if (_voices.Count > 0)
            {
                output[(written * 2)..].Clear();
                for (int i = _voices.Count - 1; i >= 0; i--)
                {
                    var (samples, frame) = _voices[i];
                    int n = Math.Min(frames, samples.Length / 2 - frame);
                    for (int s = 0; s < n * 2; s++) output[s] += samples[2 * frame + s];
                    written = Math.Max(written, n);
                    if (frame + n == samples.Length / 2) _voices.RemoveAt(i);
                    else _voices[i] = (samples, frame + n);
                }
                for (int s = 0; s < written * 2; s++) output[s] = Math.Clamp(output[s], -1f, 1f);
            }
            // Once the device sees EOF, the next audition needs a fresh stream.
            if (written == 0) _ended = true;
            return written * WaveFormat.BlockAlign;
        }
    }
}