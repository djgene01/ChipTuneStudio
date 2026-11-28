using System;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace ChipTuneStudio.App.Audio;

/// <summary>
/// MP3 export through the MP3 encoder that ships with Windows (Media Foundation), via NAudio.
/// Deliberately free of ChipTuneStudio.Core and WPF types: plain float samples in, a file out.
/// Safe to call from any thread (UI/STA or worker/MTA); calls are serialized.
/// </summary>
public static class Mp3Encoder
{
    private const int Channels = 2;

    /// <summary>Sample rates the Windows MP3 encoder accepts, in order of preference as a resampling target.</summary>
    private static readonly int[] FallbackSampleRates = { 44100, 48000, 32000 };

    private static readonly object StartupLock = new();
    private static readonly object EncodeLock = new();
    private static readonly object AvailabilityLock = new();
    private static bool _started;
    private static bool? _available;
    private static string? _unavailableReason;

    /// <summary>
    /// Encodes interleaved stereo float samples (L,R,L,R..., nominal range -1..1, clamped) to an MP3 file.
    /// </summary>
    /// <param name="interleavedStereo">Interleaved stereo samples; length must be even and non-zero.</param>
    /// <param name="sampleRate">Sample rate of the input in Hz. Rates the encoder does not accept are resampled to 44.1 kHz.</param>
    /// <param name="path">Output file. Written to a temp file first and moved into place, so a failed encode leaves nothing behind.</param>
    /// <param name="bitrateKbps">Desired bitrate; the nearest bitrate the encoder supports is used.</param>
    /// <exception cref="InvalidOperationException">No MP3 encoder is installed (e.g. Windows N without the Media Feature Pack) or the encode failed.</exception>
    public static void Encode(float[] interleavedStereo, int sampleRate, string path, int bitrateKbps = 192)
    {
        ArgumentNullException.ThrowIfNull(interleavedStereo);
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Output path is empty.", nameof(path));
        if (interleavedStereo.Length == 0) throw new ArgumentException("There is no audio to encode.", nameof(interleavedStereo));
        if (interleavedStereo.Length % Channels != 0) throw new ArgumentException("Sample count must be even (interleaved stereo).", nameof(interleavedStereo));
        if (sampleRate < 8000 || sampleRate > 192000) throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "Sample rate must be 8000..192000 Hz.");
        if (bitrateKbps <= 0) throw new ArgumentOutOfRangeException(nameof(bitrateKbps), bitrateKbps, "Bitrate must be positive.");

        string fullPath = Path.GetFullPath(path);
        RunOnMta(() =>
        {
            lock (EncodeLock) EncodeCore(interleavedStereo, sampleRate, fullPath, bitrateKbps);
        });
    }

    /// <summary>True when Windows has an MP3 encoder this class can use; otherwise <paramref name="reason"/> says why not.</summary>
    public static bool IsAvailable(out string? reason)
    {
        lock (AvailabilityLock)
        {
            if (_available is null)
            {
                try
                {
                    bool found = false;
                    RunOnMta(() =>
                    {
                        EnsureStarted();
                        found = FallbackSampleRates.Any(r => GetBitrates(r).Length > 0);
                    });
                    _available = found;
                    _unavailableReason = found ? null : NoEncoderMessage;
                }
                catch (Exception ex)
                {
                    _available = false;
                    _unavailableReason = "Windows Media Foundation is not available: " + ex.Message;
                }
            }
            reason = _unavailableReason;
            return _available.Value;
        }
    }

    private const string NoEncoderMessage =
        "No MP3 encoder is installed in Windows (Media Foundation). On Windows N/KN editions install the " +
        "\"Media Feature Pack\" from Settings > Apps > Optional features, or export as WAV instead.";

    private static void EncodeCore(float[] samples, int sampleRate, string fullPath, int bitrateKbps)
    {
        try
        {
            EnsureStarted();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Windows Media Foundation is not available: " + ex.Message, ex);
        }

        // Rates the Windows MP3 encoder has no output type for are resampled (low MPEG-2 rates such as 22.05 kHz encode natively, capped at 80 kbps).
        int targetRate = sampleRate;
        if (GetBitrates(sampleRate).Length == 0)
        {
            targetRate = FallbackSampleRates.FirstOrDefault(r => r != sampleRate && GetBitrates(r).Length > 0);
            if (targetRate == 0) throw new InvalidOperationException(NoEncoderMessage);
        }

        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        // NAudio picks the container from the file extension, so the temp file must end in .mp3 too.
        string tempPath = Path.Combine(dir ?? "", "~" + Path.GetFileNameWithoutExtension(fullPath) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp.mp3");

        MediaFoundationResampler? resampler = null;
        try
        {
            IWaveProvider source = new FloatToPcm16Provider(samples, sampleRate);
            if (targetRate != sampleRate)
            {
                resampler = new MediaFoundationResampler(source, new WaveFormat(targetRate, 16, Channels)) { ResamplerQuality = 60 };
                source = resampler;
            }

            // SelectMediaType returns the encoder output type whose bitrate is nearest to the request.
            var mediaType = MediaFoundationEncoder.SelectMediaType(AudioSubtypes.MFAudioFormat_MP3, source.WaveFormat, bitrateKbps * 1000)
                            ?? throw new InvalidOperationException(NoEncoderMessage);
            using (var encoder = new MediaFoundationEncoder(mediaType))
                encoder.Encode(tempPath, source);

            var info = new FileInfo(tempPath);
            if (!info.Exists || info.Length == 0)
                throw new InvalidOperationException("The Windows MP3 encoder produced no output.");
            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch (Exception ex)
        {
            TryDelete(tempPath);
            if (ex is InvalidOperationException or IOException or UnauthorizedAccessException) throw;
            throw new InvalidOperationException("MP3 encoding failed: " + ex.Message, ex);
        }
        finally
        {
            resampler?.Dispose();
        }
    }

    private static int[] GetBitrates(int sampleRate)
    {
        try { return MediaFoundationEncoder.GetEncodeBitrates(AudioSubtypes.MFAudioFormat_MP3, sampleRate, Channels); }
        catch { return Array.Empty<int>(); }
    }

    private static void EnsureStarted()
    {
        if (_started) return;
        lock (StartupLock)
        {
            if (_started) return;
            MediaFoundationApi.Startup(); // never shut down: process-wide, released at exit
            _started = true;
        }
    }

    /// <summary>Runs inline on an MTA thread, otherwise (WPF UI thread = STA) on a dedicated MTA thread, rethrowing its exception.</summary>
    private static void RunOnMta(Action action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA)
        {
            action();
            return;
        }
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        })
        { IsBackground = true, Name = "Mp3Encoder" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private static void TryDelete(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); } catch { /* best effort */ }
    }

    /// <summary>Streams the float buffer as 16-bit PCM without making a second full-size copy.</summary>
    private sealed class FloatToPcm16Provider : IWaveProvider
    {
        private readonly float[] _samples;
        private int _position;

        public FloatToPcm16Provider(float[] samples, int sampleRate)
        {
            _samples = samples;
            WaveFormat = new WaveFormat(sampleRate, 16, Channels);
        }

        public WaveFormat WaveFormat { get; }

        public int Read(byte[] buffer, int offset, int count)
        {
            int n = Math.Min(count / 2, _samples.Length - _position);
            for (int i = 0; i < n; i++)
            {
                float f = _samples[_position + i];
                int v = float.IsNaN(f) ? 0 : (int)MathF.Round(Math.Clamp(f, -1f, 1f) * 32767f);
                buffer[offset++] = (byte)v;
                buffer[offset++] = (byte)(v >> 8);
            }
            _position += n;
            return n * 2;
        }
    }
}
