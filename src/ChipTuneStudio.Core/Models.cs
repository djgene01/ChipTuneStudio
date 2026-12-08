using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChipTuneStudio.Core;

/// <summary>A single note on a (monophonic) channel. Time is measured in steps.</summary>
public sealed class Note
{
    public int Step { get; set; }
    public int Length { get; set; } = 1;
    /// <summary>MIDI note number (60 = C4).</summary>
    public int Pitch { get; set; } = 60;
    /// <summary>Tracker-style volume 0..15.</summary>
    public int Volume { get; set; } = 15;
    /// <summary>Instrument id override; null = use the channel's instrument.</summary>
    public int? Instrument { get; set; }
    /// <summary>
    /// Optional key velocity 0..127 (studio console only). null = derived from Volume (volume 15 = 127).
    /// Velocity never changes the loudness directly (Volume does); it drives the instrument filter's velocityAmount
    /// and the DX operators' velocity sensitivity (brighter / louder operators).
    /// </summary>
    public int? Velocity { get; set; }
    /// <summary>Optional per-note pan offset -1..1 added to the track pan (studio console only).</summary>
    public double? Pan { get; set; }
    [JsonIgnore] public int End => Step + Length;
}

public sealed class Channel
{
    public string Name { get; set; } = "";
    public int Instrument { get; set; }
    public double Volume { get; set; } = 1.0;
    /// <summary>-1 = left, 0 = centre, 1 = right. Ignored on mono consoles.</summary>
    public double Pan { get; set; }
    public bool Muted { get; set; }
    /// <summary>Studio console: role of an added track ("lead", "pad", "bass", "drums", ...; template channels have theirs from the console). Omitted when null.</summary>
    public string? Role { get; set; }
    /// <summary>Studio console: notes this track can play at once (1..32), overriding the console's 8. Omitted when null; ignored on the classic consoles.</summary>
    public int? Polyphony { get; set; }
    /// <summary>Post-fader send level 0..1 into the song reverb (song.fx.reverb). 0 = none (omitted from JSON).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double ReverbSend { get; set; }
    /// <summary>Post-fader send level 0..1 into the song delay (song.fx.delay).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double DelaySend { get; set; }
    /// <summary>Post-fader send level 0..1 into the song chorus (song.fx.chorus).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double ChorusSend { get; set; }
    /// <summary>Sidechain ducking: this channel's gain dips whenever the source channel plays (kick-pumping pads / bass).</summary>
    public DuckSettings? Duck { get; set; }
    /// <summary>Simple channel equaliser (low cut, high cut, two shelves).</summary>
    public ChannelEq? Eq { get; set; }
    /// <summary>Automation lanes: volume, pan, cutoff, resonance, pitchBend, reverbSend, delaySend, chorusSend.</summary>
    public List<AutomationLane>? Automation { get; set; }
    public List<Note> Notes { get; set; } = new();

    /// <summary>
    /// Insert a note. polyphony 1 (classic chip channel): anything it overlaps is trimmed/removed.
    /// polyphony &gt; 1: overlapping notes are kept (chords); only an overlapping note with the SAME pitch is trimmed/replaced.
    /// </summary>
    public void Place(Note n, int polyphony = 1)
    {
        if (polyphony > 1)
        {
            foreach (var e in Notes.ToList())
            {
                if (ReferenceEquals(e, n) || e.Pitch != n.Pitch) continue;
                if (e.Step >= n.Step && e.Step < n.End) Notes.Remove(e);
                else if (e.Step < n.Step && e.End > n.Step) e.Length = n.Step - e.Step;
            }
            if (!Notes.Contains(n)) Notes.Add(n);
            Notes.Sort((a, b) => a.Step != b.Step ? a.Step.CompareTo(b.Step) : a.Pitch.CompareTo(b.Pitch));
            return;
        }
        foreach (var e in Notes.ToList())
        {
            if (ReferenceEquals(e, n)) continue;
            if (e.Step >= n.Step && e.Step < n.End) Notes.Remove(e);
            else if (e.Step < n.Step && e.End > n.Step) e.Length = n.Step - e.Step;
        }
        if (!Notes.Contains(n)) Notes.Add(n);
        Notes.Sort((a, b) => a.Step.CompareTo(b.Step));
    }
}

public sealed class FmOperator
{
    /// <summary>Frequency multiplier (0.5, 1, 2, ... 15).</summary>
    public double Multiple { get; set; } = 1;
    /// <summary>Attenuation 0..127 in 0.75 dB steps (0 = loudest), like YM2612 "TL".</summary>
    public int Level { get; set; }
    public int AttackMs { get; set; }
    public int DecayMs { get; set; } = 400;
    public double Sustain { get; set; } = 0.7;
    public int ReleaseMs { get; set; } = 200;
    public double DetuneCents { get; set; }
    /// <summary>OPL operator waveform (adlib: 0..3, opl3: 0..7): 0 sine, 1 half sine, 2 absolute sine, 3 quarter (pulse) sine,
    /// 4 alternating sine, 5 "camel" sine, 6 square, 7 logarithmic sawtooth. Ignored by the other FM chips.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Wave { get; set; }
    /// <summary>OPL tremolo switch: the chip's fixed 3.7 Hz / 1 dB amplitude LFO acts on this operator.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Tremolo { get; set; }
    /// <summary>OPL vibrato switch: the chip's fixed 6.1 Hz / 7 cent pitch LFO acts on this operator.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Vibrato { get; set; }
}

public sealed class FmPatch
{
    /// <summary>YM2612 / YM2151 algorithm 0..7. OPL: 2 operators = 0 FM (op1 modulates op2) / 1 additive;
    /// 4 operators = 0 (1>2>3>4), 1 (1 + 2>3>4), 2 (1>2 + 3>4), 3 (1 + 2>3 + 4).</summary>
    public int Algorithm { get; set; }
    /// <summary>Operator 1 self-feedback 0..7.</summary>
    public int Feedback { get; set; }
    public List<FmOperator> Operators { get; set; } = new();
    /// <summary>The LAST operator outputs noise instead of its tone (note pitch = noise colour). OPL consoles: any channel
    /// (in the style of the chip's rhythm mode); x68000: only channel FM 8, as on the YM2151. Ignored elsewhere.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Noise { get; set; }
}

public sealed class Instrument
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Hint: which channel kind this instrument is designed for.</summary>
    public string For { get; set; } = "";
    /// <summary>Suggested pitch (MIDI) - mainly for drum instruments.</summary>
    public int? DefaultNote { get; set; }

    // Software volume envelope (stepped at 60 Hz like a real sound driver).
    public int AttackMs { get; set; }
    public int DecayMs { get; set; }
    public double Sustain { get; set; } = 1.0;
    public int ReleaseMs { get; set; }
    /// <summary>Shape of the volume envelope: null / "linear" (straight ramps, the classic sound driver) or
    /// "exponential" (fast-rising attack, natural exponential decay and release; every console).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? EnvelopeCurve { get; set; }

    /// <summary>Pulse duty index (meaning depends on the chip).</summary>
    public int Duty { get; set; }
    /// <summary>Duty per 60 Hz frame from note start; the last value is held.</summary>
    public int[]? DutySeq { get; set; }
    /// <summary>Semitone offsets cycled every 60 Hz frame (classic chiptune chords).</summary>
    public int[]? Arpeggio { get; set; }
    public double VibratoDepth { get; set; }
    public double VibratoRate { get; set; } = 6;
    public int VibratoDelayMs { get; set; }
    /// <summary>Pitch sweep in semitones per 60 Hz frame (negative = falling, for kicks/toms).</summary>
    public double SlideSemisPerFrame { get; set; }

    /// <summary>Waveform / sample / tone type name; meaning depends on the channel kind.</summary>
    public string? Wave { get; set; }
    /// <summary>Custom wavetable (values 0..15 for Game Boy, 0..31 for PC Engine).</summary>
    public int[]? WaveData { get; set; }
    /// <summary>Use the chip's short/periodic ("metallic") noise mode.</summary>
    public bool NoiseShort { get; set; }
    /// <summary>AY: fixed noise period 1..31 (0 = follow the note pitch).</summary>
    public int NoisePeriod { get; set; }

    /// <summary>SID pulse width in percent (0 = 50).</summary>
    public double PulseWidth { get; set; }
    public double PwmDepth { get; set; }
    public double PwmRate { get; set; }

    public FmPatch? Fm { get; set; }

    // ---- synth features (studio console only; ignored by the authentic console chips)

    /// <summary>Per-voice resonant filter with its own envelope / LFO.</summary>
    public FilterSettings? Filter { get; set; }
    /// <summary>Per-voice waveshaper / bit crusher / sample-rate reducer after the filter.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DistortionSettings? Distortion { get; set; }
    /// <summary>Unison (stacked detuned oscillators) for the pulse / saw / triangle / sine / supersaw waves.</summary>
    public UnisonSettings? Unison { get; set; }
    /// <summary>Level 0..1 of a square sub-oscillator one octave below (pulse / saw / triangle / sine / supersaw waves).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double SubLevel { get; set; }
    /// <summary>Portamento time in ms: each note glides in from the pitch of the previous note on the track (0 = off).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int GlideMs { get; set; }
    /// <summary>Yamaha DX7 style 6-operator FM patch. Takes precedence over fm / waveData / wave.</summary>
    public DxPatch? Dx { get; set; }
    /// <summary>Analog-style multi-oscillator patch (up to 3 oscillators, sync, ring, noise, pitch envelope).</summary>
    public AnalogPatch? Analog { get; set; }
    /// <summary>Synthesised drum-machine voice (808 / 909 style kick, snare, hats, clap, ...).</summary>
    public DrumPatch? Drum { get; set; }
    /// <summary>Embedded user sample (WAV / SoundFont import): studio console and the sample channels of SNES, Amiga, X68000, NES.</summary>
    public SampleData? Sample { get; set; }

    public override string ToString() => $"{Id}: {Name}";
}

public sealed class Song
{
    public string Name { get; set; } = "Untitled";
    public string ConsoleId { get; set; } = "nes";
    public double Bpm { get; set; } = 150;
    public int StepsPerBeat { get; set; } = 4;
    public int LengthSteps { get; set; } = 64;
    public bool Loop { get; set; } = true;
    public bool EchoEnabled { get; set; } = true;
    /// <summary>Python source of the script that generated this song (null for hand-made songs).</summary>
    public string? Script { get; set; }
    public List<Channel> Channels { get; set; } = new();
    public List<Instrument> Instruments { get; set; } = new();
    /// <summary>Send effects and master dynamics (reverb, delay, chorus, compressor, look-ahead limiter). null = classic signal path.</summary>
    public SongFx? Fx { get; set; }
    /// <summary>Song-level automation lanes: master.volume, fx.reverb.level, fx.delay.level, fx.delay.feedback, fx.chorus.level.</summary>
    public List<AutomationLane>? Automation { get; set; }

    [JsonIgnore] public double StepSeconds => 60.0 / Math.Max(1, Bpm) / Math.Max(1, StepsPerBeat);
    [JsonIgnore] public double DurationSeconds => LengthSteps * StepSeconds;

    public Instrument? FindInstrument(int id) => Instruments.FirstOrDefault(i => i.Id == id);
    public Instrument? FindInstrument(string name) =>
        Instruments.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
}

public static class ProjectIO
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public static string ToJson(Song s) => JsonSerializer.Serialize(s, Options);
    public static Song FromJson(string json) =>
        JsonSerializer.Deserialize<Song>(json, Options) ?? throw new InvalidDataException("Empty project file");
    public static void Save(Song s, string path) => File.WriteAllText(path, ToJson(s));
    public static Song Load(string path) => FromJson(File.ReadAllText(path));
    public static Song Clone(Song s) => FromJson(ToJson(s));

    /// <summary>
    /// Structural check of a deserialized project (JSON can put null where the engine expects objects, or lengths that
    /// cannot be rendered). Returns a description of the first problem, or null if the song is safe to render.
    /// Nothing is modified.
    /// </summary>
    public static string? FindProblem(Song s)
    {
        if (s.ConsoleId == null) return "consoleId is null";
        if (!double.IsFinite(s.Bpm) || s.Bpm <= 0) return $"bpm must be a positive number (is {s.Bpm})";
        if (s.StepsPerBeat < 1) return $"stepsPerBeat must be at least 1 (is {s.StepsPerBeat})";
        if (s.LengthSteps < 1) return $"lengthSteps must be at least 1 (is {s.LengthSteps})";
        if (s.DurationSeconds * Renderer.SampleRate > Renderer.MaxFrames)
            return $"lengthSteps {s.LengthSteps} at {s.Bpm} bpm is {s.DurationSeconds / 60:0} minutes; the limit is {Renderer.MaxFrames / Renderer.SampleRate / 60} minutes";
        if (s.Channels == null) return "channels is null";
        if (s.Instruments == null) return "instruments is null";
        for (int i = 0; i < s.Instruments.Count; i++)
        {
            var ins = s.Instruments[i];
            if (ins == null) return $"instruments[{i}] is null";
            if (ins.Fm != null && (ins.Fm.Operators == null || ins.Fm.Operators.Contains(null!)))
                return $"instruments[{i}] ('{ins.Name}'): fm.operators is null or contains null";
            if (ins.Dx != null && (ins.Dx.Operators == null || ins.Dx.Operators.Contains(null!)))
                return $"instruments[{i}] ('{ins.Name}'): dx.operators is null or contains null";
            if (ins.Sample is { Data: null }) return $"instruments[{i}] ('{ins.Name}'): sample.data is null";
            if (ins.Filter is { } fl && !(double.IsFinite(fl.CutoffHz) && double.IsFinite(fl.Resonance) && double.IsFinite(fl.EnvAmount)))
                return $"instruments[{i}] ('{ins.Name}'): filter cutoffHz / resonance / envAmount must be finite numbers";
        }
        long sampleFrames = 0;
        foreach (var ins in s.Instruments) if (ins.Sample is { } sd) sampleFrames += sd.Frames;
        if (sampleFrames > SampleData.MaxProjectFrames)
            return $"the instruments embed {sampleFrames} sample frames in total; the limit is {SampleData.MaxProjectFrames} (remove or shorten samples)";
        if (LaneProblem(s.Automation, "automation") is { } sp) return sp;
        for (int c = 0; c < s.Channels.Count; c++)
        {
            var ch = s.Channels[c];
            if (ch == null) return $"channels[{c}] is null";
            if (ch.Notes == null) return $"channels[{c}].notes is null";
            if (!double.IsFinite(ch.Volume) || !double.IsFinite(ch.Pan)) return $"channels[{c}]: volume / pan must be finite numbers";
            int at = ch.Notes.IndexOf(null!);
            if (at >= 0) return $"channels[{c}].notes[{at}] is null";
            if (!double.IsFinite(ch.ReverbSend) || !double.IsFinite(ch.DelaySend) || !double.IsFinite(ch.ChorusSend))
                return $"channels[{c}]: send levels must be finite numbers";
            if (LaneProblem(ch.Automation, $"channels[{c}].automation") is { } lp) return lp;
        }
        return null;
    }

    static string? LaneProblem(List<AutomationLane>? lanes, string where)
    {
        if (lanes == null) return null;
        for (int i = 0; i < lanes.Count; i++)
        {
            var l = lanes[i];
            if (l == null) return $"{where}[{i}] is null";
            if (l.Points == null) return $"{where}[{i}].points is null";
            for (int k = 0; k < l.Points.Count; k++)
            {
                var pt = l.Points[k];
                if (pt == null) return $"{where}[{i}].points[{k}] is null";
                if (!double.IsFinite(pt.Step) || !double.IsFinite(pt.Value)) return $"{where}[{i}].points[{k}]: step / value must be finite numbers";
            }
        }
        return null;
    }
}

public static class Music
{
    static readonly string[] Names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

    public static string NoteName(int midi) => Names[((midi % 12) + 12) % 12] + (int)(Math.Floor(midi / 12.0) - 1);

    public static bool TryParseNote(string s, out int midi)
    {
        midi = 0;
        s = s.Trim();
        if (s.Length < 2) return false;
        int semi = char.ToUpperInvariant(s[0]) switch
        {
            'C' => 0, 'D' => 2, 'E' => 4, 'F' => 5, 'G' => 7, 'A' => 9, 'B' => 11, _ => -1
        };
        if (semi < 0) return false;
        int i = 1;
        while (i < s.Length && (s[i] == '#' || s[i] == 'b'))
        {
            semi += s[i] == '#' ? 1 : -1;
            i++;
        }
        if (!int.TryParse(s.AsSpan(i), out int oct)) return false;
        midi = (oct + 1) * 12 + semi;
        return midi is >= 0 and <= 127;
    }

    public static double Freq(double midi) => 440.0 * Math.Pow(2, (midi - 69) / 12.0);
}

public static class WavWriter
{
    /// <summary>Interleaved stereo float [-1,1] to 16-bit PCM WAV.</summary>
    public static byte[] ToBytes(float[] stereo, int sampleRate)
    {
        int dataLen = stereo.Length * 2;
        using var ms = new MemoryStream(44 + dataLen);
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + dataLen); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2);
        w.Write(sampleRate); w.Write(sampleRate * 4); w.Write((short)4); w.Write((short)16);
        w.Write("data"u8); w.Write(dataLen);
        foreach (var f in stereo)
            w.Write((short)Math.Round(Math.Clamp(f, -1f, 1f) * 32767f));
        w.Flush();
        return ms.ToArray();
    }

    public static void Write(string path, float[] stereo, int sampleRate) => File.WriteAllBytes(path, ToBytes(stereo, sampleRate));
}
