namespace ChipTuneStudio.Core;

/// <param name="Kind">Channel type: pulse, triangle, noise, dpcm, wave, wave+noise, square, ay, sid, tia, fm, sample, vrc6pulse, vrc6saw, opll, opl2, opl2+opl4, opm, opm+noise, adpcm, synth.</param>
/// <param name="Role">Suggested musical role (lead, harmony, bass, pad, pad2, drums, none; the studio console also uses chords, keys, arp, sub, fx, perc).</param>
/// <param name="Polyphony">Maximum simultaneous notes (1 = classic monophonic chip channel).</param>
public sealed record ChannelSpec(string Name, string Kind, string Role, string DefaultInstrument,
    int MinNote, int MaxNote, double? FixedPan = null, double DefaultPan = 0, int Polyphony = 1);

public sealed class ConsoleTemplate
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Chip { get; init; } = "";
    public string Era { get; init; } = "8-bit";
    public int Year { get; init; }
    public string Description { get; init; } = "";
    public string Tips { get; init; } = "";
    public ChannelSpec[] Channels { get; init; } = Array.Empty<ChannelSpec>();
    public Func<int, double, IVoice> VoiceFactory { get; init; } = (_, sr) => Chips.NesPulse(sr);
    public Func<List<Instrument>> InstrumentFactory { get; init; } = () => new();
    public double LowpassHz { get; init; } = 14000;
    public double MasterGain { get; init; } = 0.22;
    public bool Stereo { get; init; }
    public bool HasEcho { get; init; }
    public double DefaultBpm { get; init; } = 150;
    /// <summary>
    /// True if the console's voices implement the synth features (instrument filter / unison / subLevel / glideMs / dx,
    /// note velocity / pan, and the cutoff / resonance / pitchBend automation lanes). Only the studio console does;
    /// the authentic consoles ignore those fields. Song effects, sends, ducking, EQ and volume / pan automation work on every console.
    /// </summary>
    public bool SupportsSynthFeatures { get; init; }

    public IVoice CreateVoice(int channel, double sampleRate) => VoiceFactory(channel, sampleRate);

    /// <summary>Most channels a song of the free-form studio console may have (its template has fewer; the rest are added tracks).</summary>
    public const int MaxStudioChannels = 32;
    /// <summary>Highest per-channel polyphony override (channel.polyphony) on the studio console.</summary>
    public const int MaxPolyphony = 32;

    /// <summary>True if songs of this console may add tracks beyond the template and override a track's polyphony (the studio console).</summary>
    public bool FlexibleChannels => SupportsSynthFeatures;
    /// <summary>Most channels a song of this console may have.</summary>
    public int MaxChannels => FlexibleChannels ? Math.Max(Channels.Length, MaxStudioChannels) : Channels.Length;
    /// <summary>Number of channels of a song that this console plays (extra ones beyond MaxChannels are ignored).</summary>
    public int ChannelCount(Song song) => Math.Min(song.Channels?.Count ?? 0, MaxChannels);

    /// <summary>
    /// The spec of channel <paramref name="index"/> of a song: the template's spec, or - on the studio console - the spec of
    /// an added track (kind synth, full note range, role from channel.role), with channel.polyphony (1..32) applied.
    /// </summary>
    public ChannelSpec SpecOf(Song? song, int index)
    {
        var ch = song?.Channels != null && index >= 0 && index < song.Channels.Count ? song.Channels[index] : null;
        ChannelSpec spec;
        if (index >= 0 && index < Channels.Length) spec = Channels[index];
        else
        {
            var model = Channels.Length > 0 ? Channels[0] : new ChannelSpec("", "synth", "", "", 0, 127);
            string role = string.IsNullOrWhiteSpace(ch?.Role) ? "extra" : ch!.Role!.Trim().ToLowerInvariant();
            bool drums = role.StartsWith("drum", StringComparison.Ordinal) || role.StartsWith("perc", StringComparison.Ordinal);
            spec = new ChannelSpec(string.IsNullOrEmpty(ch?.Name) ? $"Track {index + 1}" : ch!.Name, model.Kind, role, model.DefaultInstrument,
                drums ? 0 : 12, drums ? 127 : 120, null, 0, Math.Max(1, model.Polyphony));
        }
        if (FlexibleChannels && ch?.Polyphony is int p && p >= 1) spec = spec with { Polyphony = Math.Min(p, MaxPolyphony) };
        return spec;
    }

    /// <summary>New empty song pre-configured with this console's channels and instrument set.</summary>
    public Song CreateSong(string? name = null)
    {
        var song = new Song { Name = name ?? $"New {Name} song", ConsoleId = Id, Bpm = DefaultBpm, EchoEnabled = HasEcho };
        song.Instruments = InstrumentFactory();
        for (int i = 0; i < song.Instruments.Count; i++) song.Instruments[i].Id = i + 1;
        foreach (var spec in Channels)
            song.Channels.Add(new Channel
            {
                Name = spec.Name,
                Instrument = song.FindInstrument(spec.DefaultInstrument)?.Id ?? 1,
                Pan = spec.FixedPan ?? spec.DefaultPan,
            });
        return song;
    }

    public override string ToString() => Name;
}

public static partial class Consoles
{
    public static readonly IReadOnlyList<ConsoleTemplate> All = Build();

    public static ConsoleTemplate? Find(string id) =>
        All.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    public static ConsoleTemplate Get(string id) =>
        Find(id) ?? throw new ArgumentException($"Unknown console '{id}'. Valid ids: {string.Join(", ", All.Select(c => c.Id))}");

    // ------------------------------------------------------------------ instrument helpers

    static Instrument Ins(string name, string kind, Action<Instrument>? f = null)
    {
        var i = new Instrument { Name = name, For = kind };
        f?.Invoke(i);
        return i;
    }

    /// <summary>Square/pulse melodic set. d50/d25/d12 are the chip's duty indexes (ignored on fixed-duty chips).</summary>
    static IEnumerable<Instrument> ToneSet(string kind, bool duties, int d50 = 2, int d25 = 1, int d12 = 0, string prefix = "")
    {
        yield return Ins(prefix + "Lead", kind, i => { i.Duty = d50; i.DecayMs = 150; i.Sustain = 0.75; i.ReleaseMs = 60; i.VibratoDepth = 0.25; i.VibratoDelayMs = 250; });
        if (duties)
        {
            yield return Ins(prefix + "Lead 25%", kind, i => { i.Duty = d25; i.DecayMs = 150; i.Sustain = 0.75; i.ReleaseMs = 60; i.VibratoDepth = 0.2; i.VibratoDelayMs = 250; });
            yield return Ins(prefix + "Thin 12.5%", kind, i => { i.Duty = d12; i.DecayMs = 120; i.Sustain = 0.7; i.ReleaseMs = 50; });
        }
        yield return Ins(prefix + "Pluck", kind, i => { i.Duty = d25; i.DutySeq = duties ? new[] { d12, d12, d25 } : null; i.DecayMs = 220; i.Sustain = 0.15; i.ReleaseMs = 80; });
        yield return Ins(prefix + "Arp Major", kind, i => { i.Duty = d50; i.Arpeggio = new[] { 0, 0, 4, 4, 7, 7 }; i.DecayMs = 120; i.Sustain = 0.65; i.ReleaseMs = 50; });
        yield return Ins(prefix + "Arp Minor", kind, i => { i.Duty = d50; i.Arpeggio = new[] { 0, 0, 3, 3, 7, 7 }; i.DecayMs = 120; i.Sustain = 0.65; i.ReleaseMs = 50; });
        yield return Ins(prefix + "Arp Octave", kind, i => { i.Duty = d25; i.Arpeggio = new[] { 0, 0, 12, 12 }; i.DecayMs = 120; i.Sustain = 0.65; i.ReleaseMs = 50; });
        yield return Ins(prefix + "Bass", kind, i => { i.Duty = d25; i.DecayMs = 100; i.Sustain = 0.8; i.ReleaseMs = 30; });
    }

    static IEnumerable<Instrument> NoiseSet(string kind, string? wave = null)
    {
        Instrument N(string name, int note, int decay, Action<Instrument>? f = null) => Ins(name, kind, i =>
        {
            i.Wave = wave; i.DefaultNote = note; i.DecayMs = decay; i.Sustain = 0; f?.Invoke(i);
        });
        yield return N("Noise Hat", 96, 45);
        yield return N("Noise Open Hat", 96, 240);
        yield return N("Noise Snare", 79, 140);
        yield return N("Noise Kick", 62, 90, i => i.SlideSemisPerFrame = -3);
        yield return N("Noise Crash", 88, 700);
    }

    static IEnumerable<Instrument> SampleSet(bool amiga)
    {
        const string k = "sample";
        yield return Ins("Square Lead", k, i => { i.Wave = "square"; i.DecayMs = 150; i.Sustain = 0.8; i.ReleaseMs = 80; i.VibratoDepth = 0.2; i.VibratoDelayMs = 250; });
        yield return Ins("Saw Lead", k, i => { i.Wave = "saw"; i.DecayMs = 150; i.Sustain = 0.8; i.ReleaseMs = 80; });
        yield return Ins("Flute", k, i => { i.Wave = "flute"; i.AttackMs = 50; i.ReleaseMs = 120; i.VibratoDepth = 0.2; i.VibratoRate = 5; i.VibratoDelayMs = 300; });
        yield return Ins("Strings", k, i => { i.Wave = "strings"; i.AttackMs = 120; i.ReleaseMs = 350; });
        yield return Ins("Choir", k, i => { i.Wave = "choir"; i.AttackMs = 150; i.ReleaseMs = 350; });
        yield return Ins("Brass", k, i => { i.Wave = "brass"; i.AttackMs = 35; i.DecayMs = 200; i.Sustain = 0.8; i.ReleaseMs = 100; });
        yield return Ins("Organ", k, i => { i.Wave = "organ"; i.ReleaseMs = 60; });
        yield return Ins("Piano", k, i => { i.Wave = "piano"; i.DecayMs = 1200; i.Sustain = 0.2; i.ReleaseMs = 250; });
        yield return Ins("Bell", k, i => { i.Wave = "bell"; i.ReleaseMs = 600; });
        yield return Ins("Bass", k, i => { i.Wave = "bass"; i.DecayMs = 250; i.Sustain = 0.7; i.ReleaseMs = 50; });
        if (amiga)
        {
            yield return Ins("Arp Major", k, i => { i.Wave = "square"; i.Arpeggio = new[] { 0, 0, 0, 4, 4, 4, 7, 7, 7 }; i.Sustain = 0.8; i.DecayMs = 100; });
            yield return Ins("Arp Minor", k, i => { i.Wave = "square"; i.Arpeggio = new[] { 0, 0, 0, 3, 3, 3, 7, 7, 7 }; i.Sustain = 0.8; i.DecayMs = 100; });
        }
        yield return Ins("Kick", k, i => { i.Wave = "kick"; i.DefaultNote = 60; i.ReleaseMs = 300; });
        yield return Ins("Snare", k, i => { i.Wave = "snare"; i.DefaultNote = 60; i.ReleaseMs = 300; });
        yield return Ins("Hat", k, i => { i.Wave = "hihat"; i.DefaultNote = 60; i.ReleaseMs = 100; });
        yield return Ins("Open Hat", k, i => { i.Wave = "openhat"; i.DefaultNote = 60; i.ReleaseMs = 300; });
        yield return Ins("Tom", k, i => { i.Wave = "tom"; i.DefaultNote = 60; i.ReleaseMs = 300; });
        yield return Ins("Crash", k, i => { i.Wave = "crash"; i.DefaultNote = 60; i.ReleaseMs = 800; });
    }

    static FmOperator Op(double mult, int level, int a, int d, double s, int r, double detune = 0) =>
        new() { Multiple = mult, Level = level, AttackMs = a, DecayMs = d, Sustain = s, ReleaseMs = r, DetuneCents = detune };

    static Instrument Fm(string name, int alg, int fb, FmOperator o1, FmOperator o2, FmOperator o3, FmOperator o4, Action<Instrument>? f = null) =>
        Ins(name, "fm", i => { i.Fm = new FmPatch { Algorithm = alg, Feedback = fb, Operators = { o1, o2, o3, o4 } }; f?.Invoke(i); });

    static IEnumerable<Instrument> FmSet()
    {
        yield return Fm("FM Lead", 4, 5,
            Op(1, 24, 0, 600, 0.8, 150), Op(1, 4, 5, 300, 0.9, 150),
            Op(2, 30, 0, 600, 0.7, 150, 6), Op(1, 8, 5, 300, 0.9, 150, 6),
            i => { i.VibratoDepth = 0.2; i.VibratoDelayMs = 250; });
        yield return Fm("FM E.Piano", 4, 3,
            Op(1, 34, 0, 500, 0.2, 300), Op(1, 2, 0, 1200, 0.25, 300),
            Op(14, 46, 0, 150, 0, 150), Op(1, 8, 0, 1200, 0.2, 300));
        yield return Fm("FM Bass", 0, 5,
            Op(1, 26, 0, 250, 0.4, 100), Op(1, 30, 0, 200, 0.3, 100),
            Op(0.5, 28, 0, 300, 0.5, 100), Op(1, 0, 0, 500, 0.7, 80));
        yield return Fm("FM Slap Bass", 4, 6,
            Op(1, 18, 0, 120, 0.2, 80), Op(1, 2, 0, 400, 0.5, 80),
            Op(3, 34, 0, 80, 0, 80), Op(1, 10, 0, 300, 0.4, 80));
        yield return Fm("FM Brass", 4, 4,
            Op(1, 26, 40, 300, 0.7, 150), Op(1, 2, 30, 300, 0.9, 150),
            Op(1, 30, 50, 300, 0.7, 150, -5), Op(1, 6, 30, 300, 0.9, 150, -5));
        yield return Fm("FM Strings", 4, 3,
            Op(1, 32, 200, 800, 0.8, 400, 7), Op(1, 4, 250, 800, 0.9, 500, 7),
            Op(2, 38, 200, 800, 0.8, 400, -7), Op(1, 6, 250, 800, 0.9, 500, -7));
        yield return Fm("FM Organ", 7, 2,
            Op(1, 4, 0, 400, 1, 60), Op(2, 12, 0, 400, 1, 60), Op(4, 18, 0, 400, 1, 60), Op(8, 26, 0, 400, 1, 60));
        yield return Fm("FM Bell", 4, 0,
            Op(3.5, 26, 0, 1500, 0, 1200), Op(1, 2, 0, 2200, 0, 1500),
            Op(7, 34, 0, 800, 0, 800), Op(2, 12, 0, 1800, 0, 1500));
        yield return Fm("FM Kick", 7, 4,
            Op(1, 0, 0, 180, 0, 100), Op(1, 127, 0, 1, 0, 1), Op(1, 127, 0, 1, 0, 1), Op(1, 127, 0, 1, 0, 1),
            i => { i.SlideSemisPerFrame = -5; i.DefaultNote = 50; });
        yield return Fm("FM Tom", 4, 2,
            Op(1, 30, 0, 100, 0, 100), Op(1, 0, 0, 350, 0, 200), Op(1, 127, 0, 1, 0, 1), Op(1, 127, 0, 1, 0, 1),
            i => { i.SlideSemisPerFrame = -0.8; i.DefaultNote = 48; });
    }

    // ------------------------------------------------------------------ console definitions

    static List<ConsoleTemplate> Build()
    {
        var list = new List<ConsoleTemplate>();

        // ---- NES
        Instrument[] NesExtras() => new[]
        {
            Ins("Triangle Bass", "triangle"),
            Ins("Triangle Lead", "triangle", i => { i.VibratoDepth = 0.2; i.VibratoDelayMs = 200; }),
            Ins("Tri Kick", "triangle", i => { i.SlideSemisPerFrame = -5; i.DecayMs = 110; i.Sustain = 0; i.DefaultNote = 60; }),
            Ins("Tri Tom", "triangle", i => { i.SlideSemisPerFrame = -1.5; i.DecayMs = 170; i.Sustain = 0; i.DefaultNote = 55; }),
        };
        Instrument[] Dpcm() => new[]
        {
            Ins("DPCM Kick", "dpcm", i => { i.Wave = "kick"; i.DefaultNote = 60; i.ReleaseMs = 400; }),
            Ins("DPCM Snare", "dpcm", i => { i.Wave = "snare"; i.DefaultNote = 60; i.ReleaseMs = 400; }),
            Ins("DPCM Tom", "dpcm", i => { i.Wave = "tom"; i.DefaultNote = 60; i.ReleaseMs = 400; }),
        };
        var nesChannels = new[]
        {
            new ChannelSpec("Pulse 1", "pulse", "lead", "Lead", 33, 108),
            new ChannelSpec("Pulse 2", "pulse", "harmony", "Lead 25%", 33, 108),
            new ChannelSpec("Triangle", "triangle", "bass", "Triangle Bass", 21, 96),
            new ChannelSpec("Noise", "noise", "drums", "Noise Hat", 0, 127),
            new ChannelSpec("DPCM", "dpcm", "drums", "DPCM Kick", 45, 60),
        };
        const string nesTips =
            "Pulse duty index: 0=12.5%, 1=25%, 2=50%, 3=75%. Pulse channels have 16 volume levels and cannot play below A1. " +
            "The triangle has NO volume control (note volume is ignored) and is the usual bass; 'Tri Kick' on the triangle channel gives the classic NES kick. " +
            "Noise pitch = brightness (16 rates): hats ~C7, snare ~G5, kick ~D4; noiseShort=true gives metallic noise. " +
            "DPCM plays 1-bit delta drum samples: C4 = fastest rate, each semitone lower picks the next slower of 16 rates. " +
            "Classic tricks: fast arpeggios for chords, an echo by repeating the lead on Pulse 2 a few steps later at lower volume.";
        list.Add(new ConsoleTemplate
        {
            Id = "nes", Name = "NES / Famicom", Chip = "Ricoh 2A03", Era = "8-bit", Year = 1983,
            Description = "2 pulse channels (4 duties), 1 triangle, 1 noise, 1 DPCM sample channel. Mono.",
            Tips = nesTips, Channels = nesChannels, LowpassHz = 14000, MasterGain = 0.22,
            VoiceFactory = (c, sr) => c switch { 0 or 1 => Chips.NesPulse(sr), 2 => Chips.NesTriangle(sr), 3 => Chips.NesNoise(sr), _ => Chips.NesDpcm(sr) },
            InstrumentFactory = () => ToneSet("pulse", true).Concat(NesExtras()).Concat(NoiseSet("noise")).Concat(Dpcm()).ToList(),
        });

        // ---- Famicom + VRC6
        list.Add(new ConsoleTemplate
        {
            Id = "vrc6", Name = "Famicom + Konami VRC6", Chip = "Ricoh 2A03 + VRC6", Era = "8-bit", Year = 1989,
            Description = "The NES channels plus the VRC6 expansion: 2 extra pulse channels (8 duties) and a sawtooth. Mono.",
            Tips = nesTips + " VRC6 pulse duty index 0..7 = 6.25%..50% in 6.25% steps; the VRC6 saw is great for bass and brassy leads.",
            Channels = nesChannels.Concat(new[]
            {
                new ChannelSpec("VRC6 Pulse 1", "vrc6pulse", "pad", "VRC6 Lead", 21, 108),
                new ChannelSpec("VRC6 Pulse 2", "vrc6pulse", "pad2", "VRC6 Thin", 21, 108),
                new ChannelSpec("VRC6 Saw", "vrc6saw", "none", "VRC6 Saw", 23, 96),
            }).ToArray(),
            LowpassHz = 14000, MasterGain = 0.18,
            VoiceFactory = (c, sr) => c switch
            {
                0 or 1 => Chips.NesPulse(sr), 2 => Chips.NesTriangle(sr), 3 => Chips.NesNoise(sr), 4 => Chips.NesDpcm(sr),
                5 or 6 => Chips.Vrc6Pulse(sr), _ => Chips.Vrc6Saw(sr)
            },
            InstrumentFactory = () => ToneSet("pulse", true).Concat(NesExtras()).Concat(NoiseSet("noise")).Concat(Dpcm()).Concat(new[]
            {
                Ins("VRC6 Lead", "vrc6pulse", i => { i.Duty = 3; i.DecayMs = 150; i.Sustain = 0.75; i.ReleaseMs = 60; i.VibratoDepth = 0.2; i.VibratoDelayMs = 250; }),
                Ins("VRC6 Thin", "vrc6pulse", i => { i.Duty = 0; i.DecayMs = 120; i.Sustain = 0.7; i.ReleaseMs = 50; }),
                Ins("VRC6 PWM", "vrc6pulse", i => { i.DutySeq = new[] { 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7 }; i.Sustain = 0.8; i.DecayMs = 200; i.ReleaseMs = 60; }),
                Ins("VRC6 Saw", "vrc6saw", i => { i.DecayMs = 150; i.Sustain = 0.8; i.ReleaseMs = 50; }),
            }).ToList(),
        });

        // ---- Game Boy
        list.Add(new ConsoleTemplate
        {
            Id = "gb", Name = "Game Boy", Chip = "Sharp LR35902 APU (DMG)", Era = "8-bit", Year = 1989,
            Description = "2 pulse channels (4 duties), 1 programmable 4-bit wavetable channel, 1 noise. Stereo (channels pan left/centre/right).",
            Tips = "Pulse duty index: 0=12.5%, 1=25%, 2=50%, 3=75%; pulses cannot play below C2. " +
                   "The Wave channel plays a 32-step 4-bit wavetable (instrument 'wave' name: " + string.Join("/", Waves.Names) + ", or custom waveData of 32 values 0..15) and has only 4 volume levels (100/50/25/0%) - it is the usual bass. " +
                   "Noise pitch = brightness; noiseShort=true is the metallic 7-bit mode. Pan is authentic only at -1, 0 or 1.",
            Channels = new[]
            {
                new ChannelSpec("Pulse 1", "pulse", "lead", "Lead", 36, 108),
                new ChannelSpec("Pulse 2", "pulse", "harmony", "Lead 25%", 36, 108),
                new ChannelSpec("Wave", "wave", "bass", "Wave Bass", 24, 96),
                new ChannelSpec("Noise", "noise", "drums", "Noise Hat", 0, 127),
            },
            LowpassHz = 12000, MasterGain = 0.25, Stereo = true,
            VoiceFactory = (c, sr) => c switch { 0 or 1 => Chips.GbPulse(sr), 2 => Chips.GbWave(sr), _ => Chips.GbNoise(sr) },
            InstrumentFactory = () => ToneSet("pulse", true).Concat(new[]
            {
                Ins("Wave Bass", "wave", i => i.Wave = "triangle"),
                Ins("Wave Saw", "wave", i => i.Wave = "saw"),
                Ins("Wave Organ", "wave", i => i.Wave = "organ"),
                Ins("Wave Square", "wave", i => i.Wave = "square"),
                Ins("Wave Kick", "wave", i => { i.Wave = "sine"; i.SlideSemisPerFrame = -5; i.DecayMs = 110; i.Sustain = 0; i.DefaultNote = 55; }),
            }).Concat(NoiseSet("noise")).ToList(),
        });

        // ---- Master System
        list.Add(new ConsoleTemplate
        {
            Id = "sms", Name = "Sega Master System / Game Gear", Chip = "TI SN76489 PSG", Era = "8-bit", Year = 1985,
            Description = "3 square-wave channels (fixed 50% duty) and 1 noise channel. Mono.",
            Tips = "Squares are always 50% duty with 16 volume steps of 2 dB, and cannot play below A2 - write bass an octave higher than usual. " +
                   "The noise channel has only 3 fixed pitches (pick notes around C5 / C4 / C3) and noiseShort=true gives 'periodic' buzzy noise. " +
                   "Use arpeggio instruments for chords and volume differences between the three squares for depth.",
            Channels = new[]
            {
                new ChannelSpec("Square 1", "square", "lead", "Lead", 45, 108),
                new ChannelSpec("Square 2", "square", "harmony", "Pluck", 45, 108),
                new ChannelSpec("Square 3", "square", "bass", "Bass", 45, 108),
                new ChannelSpec("Noise", "noise", "drums", "Noise Hat", 0, 127),
            },
            LowpassHz = 13000, MasterGain = 0.24,
            VoiceFactory = (c, sr) => c < 3 ? Chips.SnSquare(sr) : Chips.SnNoise(sr),
            InstrumentFactory = () => ToneSet("square", false).Concat(NoiseSet("noise")).ToList(),
        });

        // ---- Master System FM (YM2413 OPLL + SN76489 PSG)
        list.Add(BuildSmsFm());

        // ---- Atari 2600
        list.Add(new ConsoleTemplate
        {
            Id = "atari2600", Name = "Atari 2600", Chip = "Atari TIA", Era = "8-bit", Year = 1977,
            Description = "2 channels, each with a selectable tone type and only 32 pitches per type - famously out of tune. Mono.",
            Tips = "Each tone type (instrument 'wave': square, lead, bass, buzz, noise) has just 32 available pitches from a 5-bit divider, so most notes snap to the nearest available (often detuned) pitch - that is the authentic TIA sound. " +
                   "'square' covers roughly B4 and up, 'lead' is lower (about E3-E6), 'bass' is the gritty low register (about C1-C4). " +
                   "With only 2 channels, alternate bass and drums on one channel and keep the melody on the other.",
            Channels = new[]
            {
                new ChannelSpec("Channel 0", "tia", "lead", "Lead", 24, 108),
                new ChannelSpec("Channel 1", "tia", "bass", "Bass", 24, 108),
            },
            LowpassHz = 10000, MasterGain = 0.35, DefaultBpm = 120,
            VoiceFactory = (_, sr) => Chips.Tia(sr),
            InstrumentFactory = () => new List<Instrument>
            {
                Ins("Lead", "tia", i => { i.Wave = "lead"; i.DecayMs = 150; i.Sustain = 0.7; i.ReleaseMs = 40; }),
                Ins("Square", "tia", i => { i.Wave = "square"; i.DecayMs = 150; i.Sustain = 0.7; i.ReleaseMs = 40; }),
                Ins("Bass", "tia", i => { i.Wave = "bass"; i.DecayMs = 120; i.Sustain = 0.8; }),
                Ins("Buzz", "tia", i => { i.Wave = "buzz"; i.DecayMs = 120; i.Sustain = 0.7; }),
                Ins("Kick", "tia", i => { i.Wave = "bass"; i.SlideSemisPerFrame = -2; i.DecayMs = 110; i.Sustain = 0; i.DefaultNote = 40; }),
                Ins("Noise Snare", "tia", i => { i.Wave = "noise"; i.DecayMs = 140; i.Sustain = 0; i.DefaultNote = 72; }),
                Ins("Noise Hat", "tia", i => { i.Wave = "noise"; i.DecayMs = 45; i.Sustain = 0; i.DefaultNote = 96; }),
            },
        });

        // ---- AY-3-8910
        list.Add(new ConsoleTemplate
        {
            Id = "ay", Name = "ZX Spectrum 128 / MSX / Amstrad CPC / Atari ST", Chip = "GI AY-3-8910 / YM2149", Era = "8-bit", Year = 1978,
            Description = "3 square-wave channels; each can output tone, noise or both. 16 logarithmic volume levels. Mono.",
            Tips = "Instrument 'wave' selects the channel mode: tone (default), noise, or tone+noise (set noisePeriod 1..31 for the noise colour, low = bright). " +
                   "All three channels are identical, so drums steal a tone channel: interleave short noise drums between bass or harmony notes. " +
                   "Fast arpeggios and octave arps are the signature Spectrum/Atari ST sound.",
            Channels = new[]
            {
                new ChannelSpec("Channel A", "ay", "lead", "Lead", 21, 108),
                new ChannelSpec("Channel B", "ay", "bass", "Bass", 21, 108),
                new ChannelSpec("Channel C", "ay", "drums", "Noise Hat", 21, 108),
            },
            LowpassHz = 13000, MasterGain = 0.28,
            VoiceFactory = (_, sr) => Chips.Ay(sr),
            InstrumentFactory = () => ToneSet("ay", false).Concat(new[]
            {
                Ins("Kick", "ay", i => { i.SlideSemisPerFrame = -6; i.DecayMs = 90; i.Sustain = 0; i.DefaultNote = 52; }),
                Ins("Snare", "ay", i => { i.Wave = "tone+noise"; i.NoisePeriod = 6; i.SlideSemisPerFrame = -2; i.DecayMs = 130; i.Sustain = 0; i.DefaultNote = 57; }),
            }).Concat(NoiseSet("ay", "noise")).ToList(),
        });

        // ---- C64
        list.Add(new ConsoleTemplate
        {
            Id = "c64", Name = "Commodore 64", Chip = "MOS 6581 SID", Era = "8-bit", Year = 1982,
            Description = "3 voices, each switchable between triangle, sawtooth, variable-width pulse and noise. Mono.",
            Tips = "Instrument 'wave': pulse (default), saw, triangle, noise. For pulse set pulseWidth (percent) and pwmDepth/pwmRate for the classic sweeping PWM sound. " +
                   "With only 3 voices, use fast arpeggios for chords and put drums on the same voice as the bass (kick = 'Kick' instrument, snare/hat = noise instruments) between bass notes. " +
                   "Noise pitch follows the note: high notes for hats, mid for snares.",
            Channels = new[]
            {
                new ChannelSpec("Voice 1", "sid", "lead", "Pulse Lead", 12, 106),
                new ChannelSpec("Voice 2", "sid", "bass", "Saw Bass", 12, 106),
                new ChannelSpec("Voice 3", "sid", "drums", "Hat", 12, 106),
            },
            LowpassHz = 11000, MasterGain = 0.28,
            VoiceFactory = (_, sr) => Chips.Sid(sr),
            InstrumentFactory = () => new List<Instrument>
            {
                Ins("Pulse Lead", "sid", i => { i.Wave = "pulse"; i.PulseWidth = 40; i.PwmDepth = 25; i.PwmRate = 0.7; i.DecayMs = 200; i.Sustain = 0.8; i.ReleaseMs = 100; i.VibratoDepth = 0.2; i.VibratoDelayMs = 250; }),
                Ins("Saw Lead", "sid", i => { i.Wave = "saw"; i.DecayMs = 200; i.Sustain = 0.8; i.ReleaseMs = 100; }),
                Ins("Triangle Flute", "sid", i => { i.Wave = "triangle"; i.AttackMs = 30; i.ReleaseMs = 120; i.VibratoDepth = 0.25; i.VibratoDelayMs = 200; }),
                Ins("Pluck", "sid", i => { i.Wave = "pulse"; i.PulseWidth = 25; i.DecayMs = 250; i.Sustain = 0.1; i.ReleaseMs = 80; }),
                Ins("Arp Major", "sid", i => { i.Wave = "pulse"; i.PulseWidth = 35; i.PwmDepth = 15; i.PwmRate = 1; i.Arpeggio = new[] { 0, 4, 7 }; i.DecayMs = 150; i.Sustain = 0.7; i.ReleaseMs = 60; }),
                Ins("Arp Minor", "sid", i => { i.Wave = "pulse"; i.PulseWidth = 35; i.PwmDepth = 15; i.PwmRate = 1; i.Arpeggio = new[] { 0, 3, 7 }; i.DecayMs = 150; i.Sustain = 0.7; i.ReleaseMs = 60; }),
                Ins("Pulse Bass", "sid", i => { i.Wave = "pulse"; i.PulseWidth = 20; i.PwmDepth = 12; i.PwmRate = 2; i.DecayMs = 150; i.Sustain = 0.7; i.ReleaseMs = 40; }),
                Ins("Saw Bass", "sid", i => { i.Wave = "saw"; i.DecayMs = 150; i.Sustain = 0.75; i.ReleaseMs = 40; }),
                Ins("Kick", "sid", i => { i.Wave = "triangle"; i.SlideSemisPerFrame = -7; i.DecayMs = 130; i.Sustain = 0; i.DefaultNote = 60; }),
                Ins("Snare", "sid", i => { i.Wave = "noise"; i.DecayMs = 150; i.Sustain = 0; i.DefaultNote = 76; }),
                Ins("Hat", "sid", i => { i.Wave = "noise"; i.DecayMs = 40; i.Sustain = 0; i.DefaultNote = 100; }),
            },
        });

        // ---- PC Engine
        list.Add(new ConsoleTemplate
        {
            Id = "pce", Name = "PC Engine / TurboGrafx-16", Chip = "Hudson HuC6280 PSG", Era = "16-bit", Year = 1987,
            Description = "6 wavetable channels (32-step, 5-bit waves); channels 5 and 6 can also produce noise. Stereo.",
            Tips = "Every channel plays a 32-step 5-bit wavetable: instrument 'wave' = " + string.Join("/", Waves.Names) + " or custom waveData (32 values 0..31). " +
                   "Only channels 5 and 6 can play wave='noise' instruments (hats/snares). Six channels allow real chords: spread a triad over 2-3 channels and pan them for width.",
            Channels = new[]
            {
                new ChannelSpec("Wave 1", "wave", "lead", "Square Lead", 21, 108),
                new ChannelSpec("Wave 2", "wave", "harmony", "Pluck", 21, 108, null, -0.4),
                new ChannelSpec("Wave 3", "wave", "bass", "Wave Bass", 21, 108),
                new ChannelSpec("Wave 4", "wave", "pad", "Organ", 21, 108, null, 0.4),
                new ChannelSpec("Wave 5 / Noise", "wave+noise", "drums", "Noise Hat", 0, 127),
                new ChannelSpec("Wave 6 / Noise", "wave+noise", "none", "Noise Snare", 0, 127),
            },
            LowpassHz = 13000, MasterGain = 0.2, Stereo = true,
            VoiceFactory = (c, sr) => Chips.Pce(sr, c >= 4),
            InstrumentFactory = () => new List<Instrument>
            {
                Ins("Square Lead", "wave", i => { i.Wave = "square"; i.DecayMs = 150; i.Sustain = 0.75; i.ReleaseMs = 60; i.VibratoDepth = 0.2; i.VibratoDelayMs = 250; }),
                Ins("Saw Lead", "wave", i => { i.Wave = "saw"; i.DecayMs = 150; i.Sustain = 0.75; i.ReleaseMs = 60; }),
                Ins("Sine Flute", "wave", i => { i.Wave = "sine"; i.AttackMs = 30; i.ReleaseMs = 100; i.VibratoDepth = 0.2; i.VibratoDelayMs = 200; }),
                Ins("Organ", "wave", i => { i.Wave = "organ"; i.ReleaseMs = 60; }),
                Ins("Bell", "wave", i => { i.Wave = "bell"; i.DecayMs = 600; i.Sustain = 0.1; i.ReleaseMs = 200; }),
                Ins("Pluck", "wave", i => { i.Wave = "pulse25"; i.DecayMs = 220; i.Sustain = 0.15; i.ReleaseMs = 80; }),
                Ins("Arp Major", "wave", i => { i.Wave = "square"; i.Arpeggio = new[] { 0, 0, 4, 4, 7, 7 }; i.DecayMs = 120; i.Sustain = 0.65; }),
                Ins("Arp Minor", "wave", i => { i.Wave = "square"; i.Arpeggio = new[] { 0, 0, 3, 3, 7, 7 }; i.DecayMs = 120; i.Sustain = 0.65; }),
                Ins("Wave Bass", "wave", i => { i.Wave = "bass"; i.DecayMs = 150; i.Sustain = 0.8; i.ReleaseMs = 30; }),
                Ins("Kick", "wave+noise", i => { i.Wave = "sine"; i.SlideSemisPerFrame = -6; i.DecayMs = 110; i.Sustain = 0; i.DefaultNote = 55; }),
                Ins("Noise Snare", "wave+noise", i => { i.Wave = "noise"; i.DecayMs = 140; i.Sustain = 0; i.DefaultNote = 79; }),
                Ins("Noise Hat", "wave+noise", i => { i.Wave = "noise"; i.DecayMs = 45; i.Sustain = 0; i.DefaultNote = 96; }),
            },
        });

        // ---- Genesis
        list.Add(new ConsoleTemplate
        {
            Id = "genesis", Name = "Sega Genesis / Mega Drive", Chip = "Yamaha YM2612 + TI SN76489", Era = "16-bit", Year = 1988,
            Description = "6 four-operator FM channels plus the Master System PSG (3 squares + noise). Stereo FM.",
            Tips = "FM instruments carry an 'fm' patch: algorithm 0-7 (0-3 = one carrier, bright stacked modulation; 4 = two 2-op pairs; 7 = four sine carriers/organ), feedback 0-7 on operator 1, " +
                   "and 4 operators {multiple, level (attenuation 0..127, 0 = loudest; lower modulator level = brighter), attackMs, decayMs, sustain 0..1, releaseMs, detuneCents}. " +
                   "Carriers are op 4 (alg 0-3), ops 2+4 (alg 4), ops 2-4 (alg 5-6), all (alg 7). The instrument-level ADSR is ignored on FM channels (operators have their own). " +
                   "Typical arrangement: FM lead, FM chords over 2-3 channels, FM bass, 'FM Kick'/'FM Tom' on a spare FM channel, hats and snare on PSG Noise (3 pitches only: ~C5/C4/C3). PSG squares cannot play below A2.",
            Channels = new[]
            {
                new ChannelSpec("FM 1", "fm", "lead", "FM Lead", 12, 108),
                new ChannelSpec("FM 2", "fm", "harmony", "FM E.Piano", 12, 108, null, -0.4),
                new ChannelSpec("FM 3", "fm", "bass", "FM Bass", 12, 108),
                new ChannelSpec("FM 4", "fm", "pad", "FM Strings", 12, 108, null, 0.4),
                new ChannelSpec("FM 5", "fm", "pad2", "FM Strings", 12, 108, null, -0.4),
                new ChannelSpec("FM 6", "fm", "none", "FM Kick", 12, 108),
                new ChannelSpec("PSG 1", "square", "none", "PSG Lead", 45, 108, 0),
                new ChannelSpec("PSG 2", "square", "none", "PSG Pluck", 45, 108, 0),
                new ChannelSpec("PSG 3", "square", "none", "PSG Bass", 45, 108, 0),
                new ChannelSpec("PSG Noise", "noise", "drums", "Noise Hat", 0, 127, 0),
            },
            LowpassHz = 6000, MasterGain = 0.21, Stereo = true,
            VoiceFactory = (c, sr) => c < 6 ? Chips.Fm(sr) : c < 9 ? Chips.SnSquare(sr) : Chips.SnNoise(sr),
            InstrumentFactory = () => FmSet().Concat(ToneSet("square", false, prefix: "PSG ")).Concat(NoiseSet("noise")).ToList(),
        });

        // ---- SNES
        list.Add(new ConsoleTemplate
        {
            Id = "snes", Name = "Super Nintendo / Super Famicom", Chip = "Sony SPC700 + S-DSP", Era = "16-bit", Year = 1990,
            Description = "8 sample-playback channels with smooth (gaussian-style) interpolation, per-channel panning and the signature echo. Stereo.",
            Tips = "Every channel plays a sample chosen by the instrument's 'wave': " + string.Join("/", SampleBank.Names) + ". " +
                   "Melodic samples are tuned so the written note is the sounding note; drum samples sound natural at C4 and can be re-pitched (toms!). " +
                   "8 channels allow full arrangements: melody, 2-3 note chords on strings/piano, bass and a drum kit spread over 1-2 channels. Keep echo on for the SNES sound; pan channels for width.",
            Channels = new[]
            {
                new ChannelSpec("Channel 1", "sample", "lead", "Flute", 12, 108),
                new ChannelSpec("Channel 2", "sample", "harmony", "Piano", 12, 108, null, -0.35),
                new ChannelSpec("Channel 3", "sample", "bass", "Bass", 12, 108),
                new ChannelSpec("Channel 4", "sample", "pad", "Strings", 12, 108, null, -0.5),
                new ChannelSpec("Channel 5", "sample", "pad2", "Strings", 12, 108, null, 0.5),
                new ChannelSpec("Channel 6", "sample", "drums", "Hat", 12, 108),
                new ChannelSpec("Channel 7", "sample", "none", "Snare", 12, 108),
                new ChannelSpec("Channel 8", "sample", "none", "Bell", 12, 108, null, 0.35),
            },
            LowpassHz = 11000, MasterGain = 0.2, Stereo = true, HasEcho = true, DefaultBpm = 120,
            VoiceFactory = (_, sr) => Chips.Snes(sr),
            InstrumentFactory = () => SampleSet(false).ToList(),
        });

        // ---- Amiga
        list.Add(new ConsoleTemplate
        {
            Id = "amiga", Name = "Commodore Amiga", Chip = "MOS 8364 Paula", Era = "16-bit", Year = 1985,
            Description = "4 channels of raw 8-bit sample playback (no interpolation), hard-panned left / right / right / left - the sound of tracker MODs.",
            Tips = "Every channel plays an 8-bit sample chosen by the instrument's 'wave': " + string.Join("/", SampleBank.Names) + ". " +
                   "Panning is fixed (channels 1 and 4 left, 2 and 3 right), so balance the arrangement across both sides, e.g. bass+drums left... lead+chords right. " +
                   "With 4 channels, use the 'Arp Major/Minor' instruments for chords (the classic MOD arpeggio) and share a channel between drums and other parts.",
            Channels = new[]
            {
                new ChannelSpec("Channel 1 (L)", "sample", "bass", "Bass", 24, 96, -0.8),
                new ChannelSpec("Channel 2 (R)", "sample", "lead", "Square Lead", 24, 96, 0.8),
                new ChannelSpec("Channel 3 (R)", "sample", "drums", "Hat", 24, 96, 0.8),
                new ChannelSpec("Channel 4 (L)", "sample", "harmony", "Piano", 24, 96, -0.8),
            },
            LowpassHz = 7000, MasterGain = 0.36, Stereo = true, DefaultBpm = 125,
            VoiceFactory = (_, sr) => Chips.Amiga(sr),
            InstrumentFactory = () => SampleSet(true).ToList(),
        });

        list.AddRange(BuildYamaha());
        list.Add(BuildStudio());
        return list;
    }
}

/// <summary>Fills a song with a short generic demo tune arranged according to the console's channel roles.</summary>
public static class DemoSong
{
    static readonly int[] Roots = { 45, 41, 48, 43 };                 // A2 F2 C3 G2
    static readonly int[][] Chords = { new[] { 57, 60, 64 }, new[] { 53, 57, 60 }, new[] { 55, 60, 64 }, new[] { 55, 59, 62 } };
    static readonly (int step, int len, int pitch)[] Melody =
    {
        (0, 4, 76), (4, 2, 81), (6, 2, 84), (8, 4, 83), (12, 4, 81),
        (16, 4, 81), (20, 2, 77), (22, 2, 81), (24, 6, 84), (30, 2, 81),
        (32, 4, 79), (36, 2, 76), (38, 2, 79), (40, 4, 84), (44, 4, 88),
        (48, 6, 86), (54, 2, 83), (56, 4, 79), (60, 2, 83), (62, 2, 86),
    };

    static int Fit(int pitch, ChannelSpec spec)
    {
        while (pitch < spec.MinNote) pitch += 12;
        while (pitch > spec.MaxNote) pitch -= 12;
        return pitch;
    }

    public static void Fill(Song song, ConsoleTemplate con)
    {
        song.LengthSteps = 64;
        song.StepsPerBeat = 4;
        for (int c = 0; c < Math.Min(song.Channels.Count, con.Channels.Length); c++)
        {
            var ch = song.Channels[c];
            var spec = con.Channels[c];
            ch.Notes.Clear();
            void Add(int step, int len, int pitch, int vol, int? inst = null) =>
                ch.Place(new Note { Step = step, Length = len, Pitch = inst == null ? Fit(pitch, spec) : pitch, Volume = vol, Instrument = inst }, spec.Polyphony);

            switch (spec.Role)
            {
                case "lead":
                    foreach (var (step, len, pitch) in Melody) Add(step, len, pitch, 13);
                    break;
                case "harmony":
                    for (int s = 0; s < 64; s++) Add(s, 1, Chords[s / 16][s % 3] + (s % 4 == 3 ? 12 : 0), 8);
                    break;
                case "bass":
                    for (int s = 0; s < 64; s += 2) Add(s, 2, Roots[s / 16] + (s % 8 == 4 ? 12 : 0), 13);
                    break;
                case "pad":
                    for (int b = 0; b < 4; b++) Add(b * 16, 16, Chords[b][1], 7);
                    break;
                case "pad2":
                    for (int b = 0; b < 4; b++) Add(b * 16, 16, Chords[b][2], 7);
                    break;
                case "drums":
                {
                    Instrument? Find(string word) => song.Instruments.FirstOrDefault(i =>
                        i.For == spec.Kind && i.Name.Contains(word, StringComparison.OrdinalIgnoreCase) && !i.Name.Contains("Open"));
                    var kick = Find("Kick"); var snare = Find("Snare"); var hat = Find("Hat");
                    for (int s = 0; s < 64; s++)
                    {
                        int m = s % 16;
                        Instrument? d = m is 0 or 8 or 10 ? kick : m is 4 or 12 ? snare : s % 2 == 0 ? hat : null;
                        if (m is 4 or 12 && snare == null) d = null;
                        if (d != null) Add(s, 1, d.DefaultNote ?? 60, 12, d.Id);
                    }
                    break;
                }
            }
        }
    }
}
