namespace ChipTuneStudio.Core;

// The Yamaha FM consoles besides the Genesis: Sega Master System FM (YM2413 / OPLL + SN76489 PSG), AdLib (YM3812 / OPL2),
// Sound Blaster 16 (YMF262 / OPL3) and the Sharp X68000 (YM2151 / OPM + ADPCM). Emulations in the style of the chips, not cycle-exact ones.
public static partial class Consoles
{
    /// <summary>OPL operator: multiple, level (attenuation, 0 = loudest), attack / decay ms, sustain, release ms, waveform, tremolo, vibrato.</summary>
    static FmOperator Lo(double mult, int level, int a, int d, double s, int r, int wave = 0, bool trem = false, bool vib = false, double detune = 0) =>
        new() { Multiple = mult, Level = level, AttackMs = a, DecayMs = d, Sustain = s, ReleaseMs = r, Wave = wave, Tremolo = trem, Vibrato = vib, DetuneCents = detune };

    static FmOperator Off() => new() { Level = 127, DecayMs = 1, Sustain = 0, ReleaseMs = 1 };

    static Instrument Opl(string name, string kind, int alg, int fb, FmOperator[] ops, Action<Instrument>? f = null, bool noise = false) =>
        Ins(name, kind, i =>
        {
            i.Fm = new FmPatch { Algorithm = alg, Feedback = fb, Noise = noise, Operators = ops.ToList() };
            f?.Invoke(i);
        });

    /// <summary>Two-operator OPL instruments. full = the whole AdLib set; otherwise the selection used on the OPL3 console.</summary>
    static IEnumerable<Instrument> OplSet(bool full)
    {
        const string k = "opl2";
        yield return Opl("Lead", k, 0, 5, new[] { Lo(1, 22, 0, 600, 0.8, 150), Lo(1, 4, 5, 300, 0.9, 150, vib: true) });
        yield return Opl("Square Lead", k, 0, 0, new[] { Lo(2, 20, 0, 500, 0.8, 120), Lo(1, 4, 0, 300, 0.9, 120) },
            i => { i.VibratoDepth = 0.2; i.VibratoDelayMs = 250; });
        if (full) yield return Opl("Reed", k, 0, 3, new[] { Lo(3, 28, 0, 500, 0.7, 120), Lo(1, 0, 10, 300, 0.9, 120, wave: 1) });
        yield return Opl("E.Piano", k, 0, 2, new[] { Lo(1, 30, 0, 500, 0.2, 300), Lo(1, 3, 0, 1200, 0.25, 300) });
        if (full) yield return Opl("Tine Piano", k, 0, 0, new[] { Lo(12, 44, 0, 150, 0, 150), Lo(1, 4, 0, 1300, 0.2, 300) });
        yield return Opl("Organ", k, 1, 3, new[] { Lo(1, 8, 0, 400, 1, 60), Lo(2, 12, 0, 400, 1, 60) });
        if (full) yield return Opl("Rock Organ", k, 1, 5, new[] { Lo(1, 8, 0, 400, 1, 60, trem: true), Lo(3, 14, 0, 400, 1, 60, wave: 2, trem: true) });
        yield return Opl("Strings", k, 0, 3, new[] { Lo(1, 30, 180, 800, 0.8, 400), Lo(1, 5, 220, 800, 0.9, 500, trem: true, vib: true) });
        yield return Opl("Brass", k, 0, 4, new[] { Lo(1, 24, 40, 300, 0.7, 150), Lo(1, 3, 30, 300, 0.9, 150) });
        if (full) yield return Opl("Flute", k, 0, 0, new[] { Lo(1, 40, 30, 300, 0.6, 120), Lo(1, 4, 40, 300, 0.95, 120, vib: true) });
        yield return Opl("Bell", k, 0, 0, new[] { Lo(7, 26, 0, 1200, 0, 1000), Lo(2, 3, 0, 2200, 0, 1500) });
        if (full) yield return Opl("Marimba", k, 0, 0, new[] { Lo(4, 30, 0, 120, 0, 120), Lo(1, 3, 0, 500, 0, 300) });
        if (full) yield return Opl("Harpsichord", k, 0, 4, new[] { Lo(3, 22, 0, 400, 0.2, 150, wave: 1), Lo(1, 0, 0, 700, 0.1, 200, wave: 3) });
        yield return Opl("Pluck", k, 0, 5, new[] { Lo(1, 24, 0, 180, 0.1, 100), Lo(1, 4, 0, 350, 0.1, 150) });
        yield return Opl("Synth Bass", k, 0, 5, new[] { Lo(1, 22, 0, 220, 0.35, 100), Lo(1, 2, 0, 500, 0.7, 80) });
        yield return Opl("Slap Bass", k, 0, 6, new[] { Lo(3, 26, 0, 90, 0, 80), Lo(1, 3, 0, 350, 0.4, 80) });
        if (full) yield return Opl("Sub Bass", k, 1, 0, new[] { Lo(0.5, 10, 0, 400, 0.8, 80), Lo(1, 6, 0, 400, 0.8, 80) });
        // drums: FM kick / tom, and noise (patch.noise, in the style of the chip's rhythm mode) for snare and cymbals
        yield return Opl("Kick", k, 1, 0, new[] { Lo(1, 2, 0, 170, 0, 100), Off() }, i => { i.SlideSemisPerFrame = -5; i.DefaultNote = 50; });
        yield return Opl("Snare", k, 1, 0, new[] { Lo(1, 10, 0, 90, 0, 80), Lo(15, 6, 0, 150, 0, 120) }, i => { i.SlideSemisPerFrame = -1; i.DefaultNote = 55; }, noise: true);
        yield return Opl("Hat", k, 1, 0, new[] { Off(), Lo(1, 0, 0, 45, 0, 40) }, i => i.DefaultNote = 96, noise: true);
        yield return Opl("Open Hat", k, 1, 0, new[] { Off(), Lo(1, 2, 0, 260, 0, 200) }, i => i.DefaultNote = 96, noise: true);
        yield return Opl("Tom", k, 0, 2, new[] { Lo(1, 30, 0, 100, 0, 100), Lo(1, 2, 0, 330, 0, 200) }, i => { i.SlideSemisPerFrame = -0.8; i.DefaultNote = 48; });
        yield return Opl("Crash", k, 1, 0, new[] { Off(), Lo(1, 0, 0, 800, 0, 600) }, i => i.DefaultNote = 100, noise: true);
    }

    /// <summary>OPL3 extras: 2-operator patches with the waveforms 4..7 and 4-operator patches.</summary>
    static IEnumerable<Instrument> Opl3Set()
    {
        const string k2 = "opl2", k4 = "opl4";
        yield return Opl("Saw Lead", k2, 1, 0, new[] { Lo(1, 6, 0, 400, 0.85, 120, wave: 7), Lo(1, 10, 0, 400, 0.85, 120, wave: 7, vib: true, detune: 8) });
        yield return Opl("Square Bass", k2, 0, 0, new[] { Lo(1, 40, 0, 250, 0.4, 80), Lo(1, 2, 0, 300, 0.7, 60, wave: 6) });
        yield return Opl("Camel Pad", k2, 1, 2, new[] { Lo(1, 10, 250, 800, 0.8, 500, wave: 5, trem: true), Lo(1, 10, 300, 800, 0.8, 600, wave: 4, vib: true) });
        yield return Opl("4-Op Lead", k4, 2, 5, new[] { Lo(1, 24, 0, 600, 0.8, 150), Lo(1, 6, 5, 300, 0.9, 150, vib: true), Lo(2, 30, 0, 600, 0.7, 150, detune: 6), Lo(1, 8, 5, 300, 0.9, 150, detune: 6) });
        yield return Opl("4-Op E.Piano", k4, 2, 3, new[] { Lo(1, 34, 0, 500, 0.2, 300), Lo(1, 4, 0, 1200, 0.25, 300), Lo(12, 46, 0, 150, 0, 150), Lo(1, 8, 0, 1200, 0.2, 300) });
        yield return Opl("4-Op Strings", k4, 2, 3, new[] { Lo(1, 32, 200, 800, 0.8, 400, detune: 7), Lo(1, 6, 250, 800, 0.9, 500, trem: true, detune: 7), Lo(2, 38, 200, 800, 0.8, 400, detune: -7), Lo(1, 8, 250, 800, 0.9, 500, vib: true, detune: -7) });
        yield return Opl("4-Op Brass", k4, 0, 4, new[] { Lo(1, 36, 40, 300, 0.7, 150), Lo(1, 32, 40, 300, 0.7, 150), Lo(1, 26, 40, 300, 0.8, 150), Lo(1, 3, 30, 300, 0.9, 150) });
        yield return Opl("4-Op Bass", k4, 0, 5, new[] { Lo(1, 30, 0, 250, 0.4, 100), Lo(1, 32, 0, 200, 0.3, 100), Lo(0.5, 28, 0, 300, 0.5, 100), Lo(1, 2, 0, 500, 0.7, 80) });
        yield return Opl("4-Op Organ", k4, 3, 2, new[] { Lo(1, 10, 0, 400, 1, 60), Lo(2, 34, 0, 400, 1, 60), Lo(2, 14, 0, 400, 1, 60), Lo(4, 18, 0, 400, 1, 60, trem: true) });
        yield return Opl("4-Op Bell", k4, 2, 0, new[] { Lo(3, 26, 0, 1500, 0, 1200), Lo(1, 6, 0, 2200, 0, 1500), Lo(7, 34, 0, 800, 0, 800), Lo(2, 14, 0, 1800, 0, 1500) });
    }

    /// <summary>X68000: 4-operator OPM patches (the YM2612-style set plus a few more), two noise patches for FM 8 and the ADPCM drums.</summary>
    static IEnumerable<Instrument> OpmSet()
    {
        const string k = "opm", kn = "opm+noise", ka = "adpcm";
        Instrument Opm(string name, string kind, int alg, int fb, FmOperator o1, FmOperator o2, FmOperator o3, FmOperator o4, Action<Instrument>? f = null, bool noise = false) =>
            Opl(name, kind, alg, fb, new[] { o1, o2, o3, o4 }, f, noise);
        foreach (var i in FmSet()) { i.For = k; yield return i; }
        yield return Opm("FM Marimba", k, 4, 0, Op(4, 34, 0, 120, 0, 120), Op(1, 4, 0, 500, 0, 300), Op(10, 44, 0, 80, 0, 80), Op(1, 12, 0, 400, 0, 300));
        yield return Opm("FM Flute", k, 4, 0, Op(1, 44, 30, 300, 0.6, 120), Op(1, 4, 40, 300, 0.95, 120), Op(2, 50, 30, 300, 0.5, 120), Op(1, 20, 40, 300, 0.9, 120),
            i => { i.VibratoDepth = 0.2; i.VibratoRate = 5; i.VibratoDelayMs = 300; });
        yield return Opm("FM Clav", k, 0, 5, Op(3, 30, 0, 200, 0.2, 100), Op(1, 28, 0, 250, 0.2, 100), Op(1, 26, 0, 300, 0.3, 100), Op(1, 2, 0, 600, 0.2, 120));
        yield return Opm("FM Pad", k, 5, 2, Op(1, 34, 300, 1000, 0.8, 600), Op(1, 8, 350, 1000, 0.9, 700, -6), Op(1, 12, 350, 1000, 0.9, 700, 6), Op(2, 20, 400, 1000, 0.8, 700));
        yield return Opm("FM Saw Lead", k, 0, 6, Op(1, 26, 0, 600, 0.8, 150), Op(1, 28, 0, 600, 0.8, 150), Op(1, 24, 0, 600, 0.8, 150), Op(1, 2, 5, 300, 0.9, 150),
            i => { i.VibratoDepth = 0.2; i.VibratoDelayMs = 250; });
        yield return Opm("FM Noise Hat", kn, 7, 0, Off(), Off(), Off(), Op(1, 0, 0, 45, 0, 40), i => i.DefaultNote = 96, noise: true);
        yield return Opm("FM Noise Snare", kn, 4, 0, Op(1, 34, 0, 80, 0, 80), Op(1, 10, 0, 90, 0, 80), Off(), Op(15, 6, 0, 150, 0, 120),
            i => { i.SlideSemisPerFrame = -1; i.DefaultNote = 55; }, noise: true);
        Instrument A(string name, string wave, int rel) => Ins(name, ka, i => { i.Wave = wave; i.DefaultNote = 60; i.ReleaseMs = rel; });
        yield return A("ADPCM Kick", "kick", 300);
        yield return A("ADPCM Snare", "snare", 300);
        yield return A("ADPCM Hat", "hihat", 100);
        yield return A("ADPCM Open Hat", "openhat", 300);
        yield return A("ADPCM Tom", "tom", 300);
        yield return A("ADPCM Crash", "crash", 800);
        yield return A("ADPCM Clap", "clap", 200);
        yield return A("ADPCM Rim", "rim", 100);
    }

    const string OplPatchTips =
        "Instruments carry an 'fm' patch: feedback 0-7 on operator 1 and operators {multiple (0.5, 1..10, 12, 15), level (attenuation 0..127, 0 = loudest; a lower modulator level = brighter), " +
        "attackMs, decayMs, sustain 0..1, releaseMs, detuneCents, wave, tremolo, vibrato}. tremolo / vibrato switch the chip's fixed LFOs (3.7 Hz / 1 dB and 6.1 Hz / 7 cents) onto that operator. " +
        "The instrument-level ADSR is ignored (operators have their own). patch 'noise': true turns the last operator into noise (note pitch = brightness) - used by Snare / Hat / Crash, standing in for the chip's rhythm mode. ";

    /// <summary>YM2413 (OPLL) instruments: the 15 classic built-in ROM presets (wave 0=sine, 1=half-sine), rhythm drums, and SN76489 PSG set.</summary>
    static IEnumerable<Instrument> OpllSet()
    {
        const string k = "opll";
        // The 15 iconic YM2413 ROM presets (2-op FM, waveforms 0..1 only)
        yield return Opl("FM Violin", k, 0, 5, new[] { Lo(1, 24, 55, 600, 0.8, 180, wave: 1), Lo(1, 3, 60, 400, 0.9, 180, vib: true) });
        yield return Opl("FM Guitar", k, 0, 5, new[] { Lo(3, 22, 0, 240, 0.15, 120, wave: 1), Lo(1, 2, 0, 480, 0.12, 160) });
        yield return Opl("FM Piano", k, 0, 2, new[] { Lo(1, 28, 0, 450, 0.15, 220), Lo(1, 2, 0, 950, 0.2, 260) });
        yield return Opl("FM Flute", k, 0, 0, new[] { Lo(1, 38, 35, 300, 0.65, 120), Lo(1, 3, 45, 300, 0.95, 130, vib: true) });
        yield return Opl("FM Clarinet", k, 0, 1, new[] { Lo(2, 22, 15, 400, 0.75, 120), Lo(1, 3, 15, 350, 0.9, 120) });
        yield return Opl("FM Oboe", k, 0, 3, new[] { Lo(1, 18, 20, 400, 0.75, 120, wave: 1), Lo(1, 3, 15, 350, 0.9, 120, wave: 1) });
        yield return Opl("FM Trumpet", k, 0, 4, new[] { Lo(1, 22, 35, 300, 0.75, 140), Lo(1, 2, 25, 300, 0.9, 140) });
        yield return Opl("FM Organ", k, 1, 3, new[] { Lo(1, 6, 0, 400, 1, 70), Lo(2, 10, 0, 400, 1, 70, trem: true) });
        yield return Opl("FM Horn", k, 0, 2, new[] { Lo(1, 28, 60, 400, 0.75, 180), Lo(1, 3, 45, 400, 0.88, 180) });
        yield return Opl("FM Synth", k, 0, 6, new[] { Lo(1, 20, 0, 550, 0.8, 140, wave: 1), Lo(1, 2, 5, 300, 0.9, 140, vib: true) });
        yield return Opl("FM Harpsichord", k, 0, 5, new[] { Lo(3, 18, 0, 320, 0.12, 140, wave: 1), Lo(1, 2, 0, 580, 0.08, 160, wave: 1) });
        yield return Opl("FM Vibraphone", k, 0, 0, new[] { Lo(4, 28, 0, 350, 0, 300), Lo(1, 2, 0, 1100, 0, 600, trem: true) });
        yield return Opl("FM Synth Bass", k, 0, 5, new[] { Lo(1, 20, 0, 220, 0.35, 90, wave: 1), Lo(1, 2, 0, 480, 0.72, 80) });
        yield return Opl("FM Acoustic Bass", k, 0, 2, new[] { Lo(1, 26, 0, 180, 0.2, 90), Lo(1, 2, 0, 550, 0.35, 110) });
        yield return Opl("FM Elec Guitar", k, 0, 7, new[] { Lo(1, 16, 0, 420, 0.65, 130, wave: 1), Lo(1, 2, 0, 500, 0.8, 130, wave: 1, vib: true) });
        // YM2413 rhythm-mode percussion
        yield return Opl("FM Kick", k, 1, 0, new[] { Lo(1, 1, 0, 165, 0, 90), Off() }, i => { i.SlideSemisPerFrame = -5; i.DefaultNote = 50; });
        yield return Opl("FM Snare", k, 1, 0, new[] { Lo(1, 9, 0, 85, 0, 75), Lo(15, 5, 0, 145, 0, 110) }, i => { i.SlideSemisPerFrame = -1; i.DefaultNote = 55; }, noise: true);
        yield return Opl("FM Tom", k, 0, 2, new[] { Lo(1, 28, 0, 95, 0, 95), Lo(1, 1, 0, 310, 0, 180) }, i => { i.SlideSemisPerFrame = -0.8; i.DefaultNote = 48; });
        yield return Opl("FM Hat", k, 1, 0, new[] { Off(), Lo(1, 0, 0, 45, 0, 40) }, i => i.DefaultNote = 96, noise: true);
        yield return Opl("FM Open Hat", k, 1, 0, new[] { Off(), Lo(1, 2, 0, 240, 0, 180) }, i => i.DefaultNote = 96, noise: true);
        yield return Opl("FM Crash", k, 1, 0, new[] { Off(), Lo(1, 0, 0, 720, 0, 520) }, i => i.DefaultNote = 100, noise: true);
        // SN76489 PSG channels (same chip as base Master System)
        foreach (var i in ToneSet("square", false, prefix: "PSG ")) yield return i;
        foreach (var i in NoiseSet("noise")) yield return i;
    }

    static ConsoleTemplate BuildSmsFm() => new()
    {
        Id = "smsfm", Name = "Sega Master System FM (YM2413)", Chip = "Yamaha YM2413 (OPLL) + TI SN76489 PSG", Era = "8-bit", Year = 1987,
        Description = "9 two-operator FM channels (Yamaha YM2413 OPLL with its 15 classic ROM presets and 2 waveforms) plus the Master System SN76489 PSG (3 squares + noise). Mono. (An emulation in the style of the chips, not a cycle-exact one.)",
        Tips = "FM 1-9 are monophonic 2-operator OPLL channels: algorithm 0 = FM, 1 = additive, with waveforms 0 = sine and 1 = half-sine only. " +
               OplPatchTips +
               "The 15 classic YM2413 ROM sounds (FM Violin, FM Harpsichord, FM Organ, FM Synth, FM Synth Bass, FM Elec Guitar...) are ready to use, and you can also craft custom 2-op patches. " +
               "PSG 1-3 are fixed 50% duty SN76489 squares (cannot play below A2) and PSG Noise has 3 fixed noise rates - layer them with the FM voices for classic Master System FM sparkle and fast square arpeggios. " +
               "Arranging: FM 1-7 for melody, harpsichord/arps, bass, strings/organ and accents; FM 8 for Kick/Snare/Tom, FM 9 for Hat/Crash; PSG 1-3 for crisp 8-bit doubling and arps.",
        Channels = new[]
        {
            new ChannelSpec("FM 1", "opll", "lead", "FM Synth", 12, 108),
            new ChannelSpec("FM 2", "opll", "harmony", "FM Harpsichord", 12, 108),
            new ChannelSpec("FM 3", "opll", "bass", "FM Synth Bass", 12, 108),
            new ChannelSpec("FM 4", "opll", "pad", "FM Violin", 12, 108),
            new ChannelSpec("FM 5", "opll", "pad2", "FM Organ", 12, 108),
            new ChannelSpec("FM 6", "opll", "none", "FM Trumpet", 12, 108),
            new ChannelSpec("FM 7", "opll", "none", "FM Vibraphone", 12, 108),
            new ChannelSpec("FM 8", "opll", "drums", "FM Kick", 0, 127),
            new ChannelSpec("FM 9", "opll", "drums2", "FM Hat", 0, 127),
            new ChannelSpec("PSG 1", "square", "none", "PSG Lead", 45, 108),
            new ChannelSpec("PSG 2", "square", "none", "PSG Arp Minor", 45, 108),
            new ChannelSpec("PSG 3", "square", "none", "PSG Bass", 45, 108),
            new ChannelSpec("PSG Noise", "noise", "none", "Noise Hat", 0, 127),
        },
        LowpassHz = 12000, MasterGain = 0.22, DefaultBpm = 152,
        VoiceFactory = (c, sr) => c < 9 ? Chips.Opll(sr) : c < 12 ? Chips.SnSquare(sr) : Chips.SnNoise(sr),
        InstrumentFactory = () => OpllSet().ToList(),
    };

    static IEnumerable<ConsoleTemplate> BuildYamaha()
    {
        yield return new ConsoleTemplate
        {
            Id = "adlib", Name = "AdLib / Sound Blaster (OPL2)", Chip = "Yamaha YM3812 (OPL2)", Era = "PC", Year = 1987,
            Description = "9 two-operator FM channels with 4 operator waveforms - the sound of DOS games. Mono. (An emulation in the style of the chip, not a cycle-exact one.)",
            Tips = "Every channel is monophonic 2-operator FM. algorithm 0 = FM (operator 1 modulates operator 2: bright, evolving tones), 1 = additive (both operators sound: organs, soft basses). " +
                   OplPatchTips +
                   "wave 0..3 = sine, half sine, absolute sine, quarter (pulse) sine - waves 1-3 on the carrier give the buzzy AdLib colour. " +
                   "Arranging: 9 channels are plenty for melody + 3-note chords + bass + drums: Kick / Snare / Tom on FM 8, Hat / Crash on FM 9 (drums on one channel cut each other, like on the real card).",
            Channels = new[]
            {
                new ChannelSpec("FM 1", "opl2", "lead", "Lead", 12, 108),
                new ChannelSpec("FM 2", "opl2", "harmony", "E.Piano", 12, 108),
                new ChannelSpec("FM 3", "opl2", "bass", "Synth Bass", 12, 108),
                new ChannelSpec("FM 4", "opl2", "pad", "Strings", 12, 108),
                new ChannelSpec("FM 5", "opl2", "pad2", "Strings", 12, 108),
                new ChannelSpec("FM 6", "opl2", "none", "Organ", 12, 108),
                new ChannelSpec("FM 7", "opl2", "none", "Pluck", 12, 108),
                new ChannelSpec("FM 8", "opl2", "drums", "Kick", 0, 127),
                new ChannelSpec("FM 9", "opl2", "drums2", "Hat", 0, 127),
            },
            LowpassHz = 12000, MasterGain = 0.3, DefaultBpm = 130,
            VoiceFactory = (_, sr) => Chips.Opl2(sr),
            InstrumentFactory = () => OplSet(true).ToList(),
        };

        yield return new ConsoleTemplate
        {
            Id = "opl3", Name = "Sound Blaster 16 (OPL3)", Chip = "Yamaha YMF262 (OPL3)", Era = "PC", Year = 1992,
            Description = "6 channels that play four-operator (or two-operator) FM plus 6 two-operator channels, 8 operator waveforms. Stereo. (An emulation in the style of the chip, not a cycle-exact one.)",
            Tips = "Channels '4-Op 1..6' play 4-operator patches (instruments for 'opl4', named '4-Op ...') and 2-operator patches; 'FM 7..12' are 2-operator only - a 4-operator patch placed there plays as its first two operators. " +
                   "2-operator algorithm: 0 = FM, 1 = additive. 4-operator algorithm: 0 = 1>2>3>4 (one carrier), 1 = 1 + 2>3>4, 2 = 1>2 + 3>4 (two FM pairs), 3 = 1 + 2>3 + 4. " +
                   OplPatchTips +
                   "wave 0..7 = sine, half sine, absolute sine, quarter sine, alternating sine, camel sine, square, logarithmic sawtooth. " +
                   "Pan is authentic only at -1, 0 or 1 (the chip switches each channel to left, right or both). " +
                   "Arranging: rich 4-op lead / keys / pads on the first six channels, 2-op bass and extra voices on FM 7-10, Kick / Snare / Tom on FM 11, Hat / Crash on FM 12.",
            Channels = new[]
            {
                new ChannelSpec("4-Op 1", "opl2+opl4", "lead", "4-Op Lead", 12, 108),
                new ChannelSpec("4-Op 2", "opl2+opl4", "harmony", "4-Op E.Piano", 12, 108, null, -1),
                new ChannelSpec("4-Op 3", "opl2+opl4", "bass", "4-Op Bass", 12, 108),
                new ChannelSpec("4-Op 4", "opl2+opl4", "pad", "4-Op Strings", 12, 108, null, -1),
                new ChannelSpec("4-Op 5", "opl2+opl4", "pad2", "4-Op Strings", 12, 108, null, 1),
                new ChannelSpec("4-Op 6", "opl2+opl4", "none", "4-Op Bell", 12, 108, null, 1),
                new ChannelSpec("FM 7", "opl2", "none", "Pluck", 12, 108, null, 1),
                new ChannelSpec("FM 8", "opl2", "none", "Organ", 12, 108, null, -1),
                new ChannelSpec("FM 9", "opl2", "none", "Square Lead", 12, 108),
                new ChannelSpec("FM 10", "opl2", "none", "Synth Bass", 12, 108),
                new ChannelSpec("FM 11", "opl2", "drums", "Kick", 0, 127),
                new ChannelSpec("FM 12", "opl2", "drums2", "Hat", 0, 127),
            },
            LowpassHz = 14000, MasterGain = 0.26, Stereo = true, DefaultBpm = 125,
            VoiceFactory = (c, sr) => Chips.Opl3(sr, c < 6),
            InstrumentFactory = () => OplSet(false).Concat(Opl3Set()).ToList(),
        };

        yield return new ConsoleTemplate
        {
            Id = "x68000", Name = "Sharp X68000 / arcade (OPM)", Chip = "Yamaha YM2151 (OPM) + OKI MSM6258 ADPCM", Era = "16-bit", Year = 1987,
            Description = "8 four-operator FM channels (the arcade FM chip of the late 80s) plus one ADPCM sample channel for drums. Stereo. (An emulation in the style of the chips, not a cycle-exact one.)",
            Tips = "FM instruments carry an 'fm' patch exactly like the Genesis: algorithm 0-7 (0-3 = one carrier; 4 = two 2-op pairs; 5-6 = three carriers; 7 = four sine carriers), feedback 0-7 on operator 1, " +
                   "4 operators {multiple, level (attenuation 0..127, 0 = loudest), attackMs, decayMs, sustain 0..1, releaseMs, detuneCents}. Carriers are op 4 (alg 0-3), ops 2+4 (alg 4), ops 2-4 (alg 5-6), all (alg 7). " +
                   "The instrument-level ADSR is ignored on FM channels. Only FM 8 has the chip's noise generator: patch 'noise': true turns operator 4 into noise there ('FM Noise Hat', 'FM Noise Snare'; note pitch = brightness) and is ignored on FM 1-7. " +
                   "The ADPCM channel plays one drum sample at a time (wave: kick, snare, hihat, openhat, tom, crash, clap, rim) at five fixed speeds - C4 and above = natural, each 5 semitones lower = the next slower rate - and has no volume register (note volume is ignored; use the channel volume). " +
                   "Pan is authentic only at -1, 0 or 1. Arranging: 8 FM channels allow lead + 3-note chords + bass + pads; drums on ADPCM, hats on FM 8.",
            Channels = new[]
            {
                new ChannelSpec("FM 1", "opm", "lead", "FM Lead", 12, 108),
                new ChannelSpec("FM 2", "opm", "harmony", "FM E.Piano", 12, 108, null, -1),
                new ChannelSpec("FM 3", "opm", "bass", "FM Bass", 12, 108),
                new ChannelSpec("FM 4", "opm", "pad", "FM Strings", 12, 108, null, -1),
                new ChannelSpec("FM 5", "opm", "pad2", "FM Strings", 12, 108, null, 1),
                new ChannelSpec("FM 6", "opm", "none", "FM Brass", 12, 108, null, 1),
                new ChannelSpec("FM 7", "opm", "none", "FM Bell", 12, 108),
                new ChannelSpec("FM 8 / Noise", "opm+noise", "drums2", "FM Noise Hat", 0, 127),
                new ChannelSpec("ADPCM", "adpcm", "drums", "ADPCM Kick", 36, 84),
            },
            LowpassHz = 12000, MasterGain = 0.19, Stereo = true, DefaultBpm = 140,
            VoiceFactory = (c, sr) => c < 8 ? Chips.Opm(sr, c == 7) : Chips.Adpcm(sr),
            InstrumentFactory = () => OpmSet().ToList(),
        };
    }
}

public static partial class SynthFeatures
{
    /// <summary>Notes about FM patch features a channel of the Yamaha consoles cannot play (the renderer falls back silently).</summary>
    static void YamahaWarnings(Song s, ConsoleTemplate con, List<string> w)
    {
        if (con.Id is not ("smsfm" or "adlib" or "opl3" or "x68000") || s.Channels == null) return;
        for (int c = 0; c < s.Channels.Count && c < con.Channels.Length; c++)
        {
            var ch = s.Channels[c];
            if (ch?.Notes == null || ch.Notes.Count == 0) continue;
            string kind = con.Channels[c].Kind;
            var ids = ch.Notes.Where(n => n != null).Select(n => n.Instrument ?? ch.Instrument).Distinct();
            foreach (int id in ids)
            {
                if (s.FindInstrument(id) is not { Fm: { Operators: not null } fm } ins) continue;
                string who = $"channel {c} ('{con.Channels[c].Name}'): instrument {ins.Id} ('{ins.Name}')";
                if (kind is "opl2" or "opll" && fm.Operators.Count > 2)
                    w.Add($"{who} is a 4-operator patch on a 2-operator channel - only its first two operators play" + (con.Id == "opl3" ? " (use a '4-Op' channel)" : ""));
                if (con.Id == "smsfm" && fm.Operators.Any(o => o != null && o.Wave > 1))
                    w.Add($"{who} uses operator waveforms above 1, which the YM2413 (OPLL) does not have - it plays wave & 1 (sine / half-sine)");
                if (con.Id == "adlib" && fm.Operators.Any(o => o != null && o.Wave > 3))
                    w.Add($"{who} uses operator waveforms above 3, which need the OPL3 (opl3 console) - the OPL2 plays wave & 3");
                if (kind == "opm" && fm.Noise)
                    w.Add($"{who} has noise switched on, but only channel 'FM 8 / Noise' has the noise generator - it plays as a tone here");
            }
        }
    }
}
