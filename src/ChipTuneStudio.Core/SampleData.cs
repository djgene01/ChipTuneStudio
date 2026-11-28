using System.Text.Json.Serialization;

namespace ChipTuneStudio.Core;

/// <summary>
/// A user sample embedded in an instrument (instrument.sample): 16-bit mono PCM as base64, so a project file stays
/// self-contained. Played by the studio console (any track; through the instrument's ADSR, filter, glide, vibrato) and
/// by the sample channels of the authentic consoles (SNES, Amiga, X68000 ADPCM, NES DPCM - with that chip's own
/// character). On the studio console it takes precedence over wave / waveData / fm; dx, drum and analog take
/// precedence over it.
/// </summary>
public sealed class SampleData
{
    /// <summary>Longest sample in frames (about 23.8 s at 44.1 kHz, 2 MB of PCM). Longer data is cut off.</summary>
    public const int MaxFrames = 1 << 20;
    /// <summary>Most sample frames a whole project may embed (16 MB of PCM).</summary>
    public const int MaxProjectFrames = 8 << 20;
    public const int MinRate = 1000, MaxRate = 192000;

    /// <summary>Where the sample came from (file name / SoundFont sample name). Informational.</summary>
    public string Name { get; set; } = "";
    /// <summary>Sample rate of the data in Hz (1000..192000).</summary>
    public int Rate { get; set; } = 44100;
    /// <summary>MIDI note at which the data plays at its recorded pitch (60 = C4).</summary>
    public int RootNote { get; set; } = 60;
    /// <summary>Pitch correction in cents (-1200..1200) added to every note.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double FineTuneCents { get; set; }
    /// <summary>First frame of the loop, or -1 for a one-shot sample (plays once, then the note ends).</summary>
    public int LoopStart { get; set; } = -1;
    /// <summary>Frame after the last frame of the loop; 0 = the end of the data.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int LoopEnd { get; set; }
    /// <summary>Base64 of 16-bit little-endian mono PCM.</summary>
    public string Data { get; set; } = "";

    readonly object _lock = new();
    string? _pcmFor;
    float[] _pcm = Array.Empty<float>();
    bool _pcmBad, _pcmCut;
    Sample? _sample, _dpcm;
    (int, int, double, int, int) _key;

    /// <summary>Text shown instead of the base64 wherever a project is displayed ("&lt;12345 bytes&gt;").</summary>
    public static string Placeholder(string? data)
    {
        if (string.IsNullOrEmpty(data)) return "<0 bytes>";
        int pad = data.EndsWith("==", StringComparison.Ordinal) ? 2 : data.EndsWith('=') ? 1 : 0;
        return $"<{(long)data.Length / 4 * 3 - pad} bytes>";
    }
    public static bool IsPlaceholder(string? data) =>
        data != null && data.Length is > 8 and < 32 && data[0] == '<' && data.EndsWith(" bytes>", StringComparison.Ordinal);

    public static string Encode(float[] mono)
    {
        var bytes = new byte[mono.Length * 2];
        for (int i = 0; i < mono.Length; i++)
        {
            double v = mono[i];
            short s = (short)Math.Round(Math.Clamp(double.IsFinite(v) ? v : 0, -1, 1) * 32767);
            bytes[2 * i] = (byte)s; bytes[2 * i + 1] = (byte)(s >> 8);
        }
        return Convert.ToBase64String(bytes);
    }

    /// <summary>Decoded PCM (cached; decoded once per data string). Empty if the data is missing or not valid base64.</summary>
    float[] Pcm()
    {
        var data = Data;
        if (ReferenceEquals(data, _pcmFor)) return _pcm;
        float[] pcm = Array.Empty<float>();
        bool bad = false, cut = false;
        if (!string.IsNullOrEmpty(data) && !IsPlaceholder(data))
        {
            try
            {
                var bytes = Convert.FromBase64String(data);
                int n = bytes.Length / 2;
                if (n > MaxFrames) { n = MaxFrames; cut = true; }
                pcm = new float[n];
                for (int i = 0; i < n; i++) pcm[i] = (short)(bytes[2 * i] | bytes[2 * i + 1] << 8) / 32768f;
            }
            catch (FormatException) { bad = true; }
        }
        else if (IsPlaceholder(data)) bad = true;
        _pcm = pcm; _pcmBad = bad; _pcmCut = cut; _pcmFor = data;
        _sample = null; _dpcm = null;
        return pcm;
    }

    /// <summary>Number of frames of the decoded data (0 if there is none).</summary>
    [JsonIgnore] public int Frames { get { lock (_lock) return Pcm().Length; } }
    [JsonIgnore] public double Seconds => Frames / (double)Math.Clamp(Rate, MinRate, MaxRate);

    /// <summary>The playable sample (cached), or null if there is no usable data.</summary>
    public Sample? GetSample()
    {
        lock (_lock)
        {
            var pcm = Pcm();
            if (pcm.Length < 2) return null;
            var key = (Rate, RootNote, FineTuneCents, LoopStart, LoopEnd);
            if (_sample != null && key == _key) return _sample;
            int n = pcm.Length, ls = -1;
            float[] data = pcm;
            if (LoopStart >= 0 && LoopStart < n - 1)
            {
                int le = LoopEnd <= 0 || LoopEnd > n ? n : LoopEnd;
                if (le - LoopStart >= 2)
                {
                    ls = LoopStart;
                    if (le < n) data = pcm[..le];
                }
            }
            double fine = double.IsFinite(FineTuneCents) ? Math.Clamp(FineTuneCents, -1200, 1200) : 0;
            _key = key; _dpcm = null;
            return _sample = new Sample
            {
                Data = data, LoopStart = ls, Rate = Math.Clamp(Rate, MinRate, MaxRate),
                BaseFreq = Music.Freq(Math.Clamp(RootNote, 0, 127) - fine / 100.0),
            };
        }
    }

    /// <summary>The sample run through the NES delta modulator (cached), or null.</summary>
    public Sample? GetDpcmSample()
    {
        var s = GetSample();
        if (s == null) return null;
        lock (_lock) return _dpcm ??= SampleBank.ToDpcm(s);
    }

    /// <summary>What is wrong with this sample (shown as a warning), or null.</summary>
    public string? Problem()
    {
        int n;
        bool bad, cut;
        lock (_lock) { n = Pcm().Length; bad = _pcmBad; cut = _pcmCut; }
        if (bad) return IsPlaceholder(Data) ? "sample.data is only a placeholder (the real data is missing) - the sample is silent" : "sample.data is not valid base64 - the sample is ignored";
        if (n < 2) return "sample.data is empty - the sample is ignored";
        if (cut) return $"sample.data is longer than {MaxFrames} frames; the rest is cut off";
        if (Rate < MinRate || Rate > MaxRate) return $"sample.rate {Rate} is outside {MinRate}..{MaxRate} Hz (clamped)";
        if (RootNote < 0 || RootNote > 127) return $"sample.rootNote {RootNote} is outside 0..127 (clamped)";
        if (LoopStart >= n - 1) return $"sample.loopStart {LoopStart} is beyond the data ({n} frames) - played as a one-shot";
        if (LoopStart >= 0 && LoopEnd > 0 && (LoopEnd > n || LoopEnd - LoopStart < 2))
            return LoopEnd > n ? $"sample.loopEnd {LoopEnd} is beyond the data ({n} frames) - the loop runs to the end" : $"sample.loopEnd {LoopEnd} is not after loopStart {LoopStart} - played as a one-shot";
        return null;
    }

    /// <summary>Channel kinds whose voices can play an instrument.sample.</summary>
    public static bool KindPlays(string? kind) => kind is "synth" or "sample" or "dpcm" or "adpcm";
}

/// <summary>Decoded audio file: mono float data plus what the file says about pitch and loop.</summary>
public sealed class WavAudio
{
    public float[] Mono = Array.Empty<float>();
    public int Rate, Channels, Bits;
    public bool Float;
    /// <summary>Loop from the 'smpl' chunk (frames; end exclusive), -1 / 0 if none.</summary>
    public int LoopStart = -1, LoopEnd;
    /// <summary>MIDI root key from the 'smpl' chunk, or -1.</summary>
    public int RootNote = -1;
}

/// <summary>Options of a sample import.</summary>
public sealed class SampleImportOptions
{
    public int? RootNote;
    /// <summary>null = use the file's loop if it has one; true = loop (file loop, else the whole sample); false = one-shot.</summary>
    public bool? Loop;
    public int? LoopStart, LoopEnd;
    public bool Normalize = true;
    public bool TrimSilence = true;
}

/// <summary>WAV file reader (no dependencies) and conversion to an embedded <see cref="SampleData"/>.</summary>
public static class WavReader
{
    static uint U32(byte[] b, int o) => (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24);
    static int U16(byte[] b, int o) => b[o] | b[o + 1] << 8;
    static bool Tag(byte[] b, int o, string t) => o + 4 <= b.Length && b[o] == t[0] && b[o + 1] == t[1] && b[o + 2] == t[2] && b[o + 3] == t[3];

    /// <summary>Parse a RIFF WAVE file: PCM 8 / 16 / 24 / 32-bit or 32 / 64-bit float, any channel count (mixed to mono).</summary>
    /// <exception cref="InvalidDataException">The file is not a WAV file this reader understands.</exception>
    public static WavAudio Read(byte[] b)
    {
        if (b.Length < 12 || !Tag(b, 0, "RIFF") || !Tag(b, 8, "WAVE"))
            throw new InvalidDataException(Tag(b, 0, "RF64") ? "RF64 files are not supported (convert it to a normal WAV file)" : "not a WAV file (no RIFF / WAVE header)");
        int format = 0, channels = 0, rate = 0, bits = 0, align = 0, dataAt = -1, dataLen = 0;
        var wav = new WavAudio();
        int pos = 12;
        while (pos + 8 <= b.Length)
        {
            long size = U32(b, pos + 4);
            int body = pos + 8;
            long avail = Math.Min(size, b.Length - body);
            if (Tag(b, pos, "fmt ") && avail >= 16)
            {
                format = U16(b, body); channels = U16(b, body + 2); rate = (int)Math.Min(U32(b, body + 4), int.MaxValue);
                align = U16(b, body + 12); bits = U16(b, body + 14);
                if (format == 0xFFFE && avail >= 26) format = U16(b, body + 24); // WAVE_FORMAT_EXTENSIBLE: the sub-format
            }
            else if (Tag(b, pos, "data") && dataAt < 0) { dataAt = body; dataLen = (int)avail; }
            else if (Tag(b, pos, "smpl") && avail >= 36)
            {
                int root = (int)Math.Min(U32(b, body + 12), 1000);
                if (root <= 127) wav.RootNote = root;
                uint loops = U32(b, body + 28);
                if (loops > 0 && avail >= 36 + 24)
                {
                    long ls = U32(b, body + 36 + 8), le = (long)U32(b, body + 36 + 12) + 1; // the file's end is inclusive
                    if (ls < le && le <= int.MaxValue) { wav.LoopStart = (int)ls; wav.LoopEnd = (int)le; }
                }
            }
            if (size > int.MaxValue) break;
            pos = body + (int)size + (int)(size & 1);
            if (pos < 0) break;
        }
        if (channels < 1 || rate < 1) throw new InvalidDataException("the WAV file has no usable 'fmt ' chunk");
        if (dataAt < 0) throw new InvalidDataException("the WAV file has no 'data' chunk");
        bool isFloat = format == 3;
        if (format != 1 && format != 3)
            throw new InvalidDataException($"compressed WAV files are not supported (format tag {format}); save it as 16-bit PCM");
        if (!(isFloat ? bits is 32 or 64 : bits is 8 or 16 or 24 or 32))
            throw new InvalidDataException($"unsupported WAV sample size: {bits} bits{(isFloat ? " float" : "")}");
        if (channels > 64) throw new InvalidDataException($"unsupported channel count: {channels}");
        int bytesPer = bits / 8, frame = bytesPer * channels;
        if (align >= frame && align < 4096) frame = align; // tolerate padded block alignment
        int frames = dataLen / frame;
        var mono = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            double sum = 0;
            int o = dataAt + i * frame;
            for (int c = 0; c < channels; c++, o += bytesPer)
            {
                double v;
                if (isFloat) v = bits == 32 ? BitConverter.ToSingle(b, o) : BitConverter.ToDouble(b, o);
                else if (bits == 8) v = (b[o] - 128) / 128.0;
                else if (bits == 16) v = (short)U16(b, o) / 32768.0;
                else if (bits == 24) v = ((b[o] | b[o + 1] << 8 | (sbyte)b[o + 2] << 16)) / 8388608.0;
                else v = (int)U32(b, o) / 2147483648.0;
                sum += double.IsFinite(v) ? v : 0;
            }
            mono[i] = (float)(sum / channels);
        }
        wav.Mono = mono; wav.Rate = rate; wav.Channels = channels; wav.Bits = bits; wav.Float = isFloat;
        if (wav.LoopEnd > frames) wav.LoopEnd = frames;
        if (wav.LoopStart >= frames - 1 || wav.LoopEnd - wav.LoopStart < 2) { wav.LoopStart = -1; wav.LoopEnd = 0; }
        return wav;
    }

    /// <summary>
    /// Turn decoded audio into an embedded sample: resampled to at most 44.1 kHz, trailing silence trimmed (one-shots),
    /// normalised, cut to <see cref="SampleData.MaxFrames"/>. <paramref name="notes"/> receives what was changed.
    /// </summary>
    public static SampleData ToSample(float[] mono, int rate, string name, int rootNote, int loopStart, int loopEnd, bool normalize, bool trim, List<string>? notes = null)
    {
        if (mono.Length < 2) throw new InvalidDataException("the sample has no audio data");
        rate = Math.Clamp(rate, SampleData.MinRate, 384000);
        bool loop = loopStart >= 0 && loopStart < mono.Length - 1;
        if (loop && (loopEnd <= 0 || loopEnd > mono.Length)) loopEnd = mono.Length;
        if (loop && loopEnd - loopStart < 2) loop = false;

        if (rate > 44100)
        {
            double ratio = rate / 44100.0;
            int n = (int)(mono.Length / ratio);
            var res = new float[n];
            int box = (int)Math.Max(1, Math.Round(ratio)); // crude anti-alias: average the frames each output frame covers
            for (int i = 0; i < n; i++)
            {
                double p = i * ratio;
                int k = (int)p;
                if (box <= 1)
                {
                    double t = p - k;
                    res[i] = (float)(mono[k] + ((k + 1 < mono.Length ? mono[k + 1] : mono[k]) - mono[k]) * t);
                }
                else
                {
                    double acc = 0;
                    int cnt = 0;
                    for (int j = k; j < k + box && j < mono.Length; j++) { acc += mono[j]; cnt++; }
                    res[i] = (float)(acc / Math.Max(1, cnt));
                }
            }
            if (loop) { loopStart = (int)Math.Round(loopStart / ratio); loopEnd = Math.Min(n, (int)Math.Round(loopEnd / ratio)); }
            notes?.Add($"resampled from {rate} Hz to 44100 Hz");
            mono = res; rate = 44100;
        }
        if (loop && loopEnd < mono.Length) mono = mono[..loopEnd]; // nothing after the loop is ever heard
        if (!loop && trim)
        {
            float peak = 0;
            foreach (var v in mono) peak = Math.Max(peak, Math.Abs(v));
            float floor = Math.Max(peak * 1e-4f, 1e-5f);
            int last = mono.Length - 1;
            while (last > 1 && Math.Abs(mono[last]) <= floor) last--;
            int keep = Math.Min(mono.Length, last + 1 + rate / 100);
            if (keep < mono.Length) { notes?.Add($"trimmed {(mono.Length - keep) / (double)rate:0.00} s of trailing silence"); mono = mono[..keep]; }
        }
        if (mono.Length > SampleData.MaxFrames)
        {
            notes?.Add($"cut to {SampleData.MaxFrames} frames ({SampleData.MaxFrames / (double)rate:0.0} s); the sample was {mono.Length / (double)rate:0.0} s long");
            mono = mono[..SampleData.MaxFrames];
            if (loop && loopStart >= mono.Length - 1) loop = false;
            if (loop) loopEnd = Math.Min(loopEnd, mono.Length);
        }
        if (normalize)
        {
            float peak = 0;
            foreach (var v in mono) peak = Math.Max(peak, Math.Abs(v));
            if (peak > 1e-6f && Math.Abs(peak - 0.9f) > 0.005f)
            {
                var scaled = new float[mono.Length];
                float g = 0.9f / peak;
                for (int i = 0; i < mono.Length; i++) scaled[i] = mono[i] * g;
                mono = scaled;
            }
        }
        if (!loop && mono.Length > 64)
        {
            // a one-shot that does not end at zero would click: fade the last few milliseconds
            int fade = Math.Min(mono.Length / 4, rate / 500);
            if (fade > 1 && Math.Abs(mono[^1]) > 0.01f)
            {
                mono = (float[])mono.Clone();
                for (int i = 0; i < fade; i++) mono[mono.Length - 1 - i] *= i / (float)fade;
            }
        }
        return new SampleData
        {
            Name = name ?? "", Rate = rate, RootNote = Math.Clamp(rootNote, 0, 127),
            LoopStart = loop ? loopStart : -1, LoopEnd = loop && loopEnd < mono.Length ? loopEnd : 0,
            Data = SampleData.Encode(mono),
        };
    }

    /// <summary>WAV file bytes -> embedded sample.</summary>
    public static SampleData Import(byte[] wavBytes, string name, SampleImportOptions? o = null, List<string>? notes = null)
    {
        o ??= new SampleImportOptions();
        var wav = Read(wavBytes);
        int ls = -1, le = 0;
        if (o.Loop != false)
        {
            if (o.LoopStart is int s) { ls = s; le = o.LoopEnd ?? 0; }
            else if (wav.LoopStart >= 0) { ls = wav.LoopStart; le = wav.LoopEnd; }
            else if (o.Loop == true) { ls = 0; le = 0; }
        }
        if (ls >= wav.Mono.Length - 1 && ls >= 0) throw new InvalidDataException($"loop start {ls} is beyond the sample ({wav.Mono.Length} frames)");
        if (wav.Channels > 1) notes?.Add($"{wav.Channels} channels mixed to mono");
        return ToSample(wav.Mono, wav.Rate, name, o.RootNote ?? (wav.RootNote >= 0 ? wav.RootNote : 60), ls, le, o.Normalize, o.TrimSilence, notes);
    }
}
