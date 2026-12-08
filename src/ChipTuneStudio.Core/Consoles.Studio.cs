using System.Text.Json;
using System.Text.Json.Nodes;

namespace ChipTuneStudio.Core;

public static partial class Consoles
{
    /// <summary>Id of the free-form polyphonic console.</summary>
    public const string StudioId = "studio";

    // ------------------------------------------------------------------ "studio": free-form polyphonic console

    static IEnumerable<Instrument> StudioSet()
    {
        const string k = "synth";
        Instrument Drum(string name, string wave, int note, Action<Instrument>? f = null) =>
            Ins(name, k, i => { i.Wave = wave; i.DefaultNote = note; f?.Invoke(i); });
        Instrument FmNamed(string name) { var i = FmSet().First(x => x.Name == name); i.For = k; return i; }
        Instrument FmDrum(string name, int note) { var d = FmNamed(name); d.DefaultNote = note; return d; }

        // ---- leads
        yield return Ins("Square Lead", k, i => { i.Wave = "square"; i.Duty = 2; i.DecayMs = 150; i.Sustain = 0.75; i.ReleaseMs = 80; i.VibratoDepth = 0.25; i.VibratoDelayMs = 250; });
        yield return Ins("Pulse Lead", k, i => { i.Wave = "square"; i.Duty = 1; i.DecayMs = 150; i.Sustain = 0.75; i.ReleaseMs = 80; i.VibratoDepth = 0.2; i.VibratoDelayMs = 250; });
        yield return Ins("Thin Lead", k, i => { i.Wave = "square"; i.Duty = 0; i.DecayMs = 120; i.Sustain = 0.7; i.ReleaseMs = 60; });
        yield return Ins("PWM Lead", k, i => { i.Wave = "pulse"; i.PulseWidth = 40; i.PwmDepth = 25; i.PwmRate = 0.7; i.DecayMs = 200; i.Sustain = 0.8; i.ReleaseMs = 100; i.VibratoDepth = 0.2; i.VibratoDelayMs = 250; });
        yield return Ins("Saw Lead", k, i => { i.Wave = "saw"; i.DecayMs = 200; i.Sustain = 0.8; i.ReleaseMs = 100; i.VibratoDepth = 0.2; i.VibratoDelayMs = 250; });
        yield return Ins("Soft Lead", k, i => { i.Wave = "triangle"; i.AttackMs = 20; i.ReleaseMs = 120; i.VibratoDepth = 0.25; i.VibratoDelayMs = 200; });
        yield return Ins("Whistle", k, i => { i.Wave = "sine"; i.AttackMs = 30; i.ReleaseMs = 100; i.VibratoDepth = 0.3; i.VibratoRate = 5.5; i.VibratoDelayMs = 150; });
        yield return Ins("Flute", k, i => { i.Wave = "flute"; i.AttackMs = 50; i.ReleaseMs = 120; i.VibratoDepth = 0.2; i.VibratoRate = 5; i.VibratoDelayMs = 300; });
        yield return Ins("Brass", k, i => { i.Wave = "brass"; i.AttackMs = 35; i.DecayMs = 200; i.Sustain = 0.8; i.ReleaseMs = 100; });
        yield return FmNamed("FM Lead");
        yield return FmNamed("FM Brass");

        // ---- pads
        yield return Ins("PWM Pad", k, i => { i.Wave = "pulse"; i.PulseWidth = 35; i.PwmDepth = 20; i.PwmRate = 0.35; i.AttackMs = 350; i.DecayMs = 600; i.Sustain = 0.8; i.ReleaseMs = 700; });
        yield return Ins("Saw Pad", k, i => { i.Wave = "saw"; i.AttackMs = 300; i.DecayMs = 800; i.Sustain = 0.75; i.ReleaseMs = 600; });
        yield return Ins("Soft Pad", k, i => { i.Wave = "triangle"; i.AttackMs = 250; i.ReleaseMs = 600; });
        yield return Ins("Glass Pad", k, i => { i.Wave = "sine"; i.AttackMs = 200; i.ReleaseMs = 800; i.VibratoDepth = 0.08; i.VibratoRate = 4; i.VibratoDelayMs = 400; });
        yield return Ins("Strings", k, i => { i.Wave = "strings"; i.AttackMs = 120; i.ReleaseMs = 350; });
        yield return Ins("Choir", k, i => { i.Wave = "choir"; i.AttackMs = 150; i.ReleaseMs = 350; });
        yield return FmNamed("FM Strings");

        // ---- keys / plucked
        yield return Ins("Chip Keys", k, i => { i.Wave = "square"; i.Duty = 1; i.DutySeq = new[] { 0, 0, 1 }; i.DecayMs = 450; i.Sustain = 0.25; i.ReleaseMs = 150; });
        yield return Ins("Pluck", k, i => { i.Wave = "square"; i.Duty = 1; i.DutySeq = new[] { 0, 0, 1 }; i.DecayMs = 220; i.Sustain = 0.15; i.ReleaseMs = 80; });
        yield return Ins("Piano", k, i => { i.Wave = "piano"; i.DecayMs = 1200; i.Sustain = 0.2; i.ReleaseMs = 250; });
        yield return FmNamed("FM E.Piano");
        yield return Ins("Organ", k, i => { i.Wave = "organ"; i.ReleaseMs = 60; });
        yield return FmNamed("FM Organ");
        yield return Ins("Bell", k, i => { i.Wave = "bell"; i.ReleaseMs = 600; });
        yield return FmNamed("FM Bell");
        yield return Ins("Music Box", k, i => { i.Wave = "sine"; i.DecayMs = 500; i.Sustain = 0; i.ReleaseMs = 300; });
        yield return Ins("Harp", k, i => { i.Wave = "triangle"; i.DecayMs = 600; i.Sustain = 0; i.ReleaseMs = 300; });

        // ---- arpeggio instruments (classic one-note chiptune chords) and a pluck for sequenced arps
        yield return Ins("Arp Major", k, i => { i.Wave = "square"; i.Duty = 2; i.Arpeggio = new[] { 0, 0, 4, 4, 7, 7 }; i.DecayMs = 120; i.Sustain = 0.65; i.ReleaseMs = 50; });
        yield return Ins("Arp Minor", k, i => { i.Wave = "square"; i.Duty = 2; i.Arpeggio = new[] { 0, 0, 3, 3, 7, 7 }; i.DecayMs = 120; i.Sustain = 0.65; i.ReleaseMs = 50; });
        yield return Ins("Arp Octave", k, i => { i.Wave = "square"; i.Duty = 1; i.Arpeggio = new[] { 0, 0, 12, 12 }; i.DecayMs = 120; i.Sustain = 0.65; i.ReleaseMs = 50; });
        yield return Ins("Arp Pluck", k, i => { i.Wave = "square"; i.Duty = 0; i.DecayMs = 160; i.Sustain = 0.1; i.ReleaseMs = 120; });

        // ---- basses
        yield return Ins("Pulse Bass", k, i => { i.Wave = "square"; i.Duty = 1; i.DecayMs = 100; i.Sustain = 0.8; i.ReleaseMs = 40; });
        yield return Ins("Saw Bass", k, i => { i.Wave = "saw"; i.DecayMs = 150; i.Sustain = 0.75; i.ReleaseMs = 40; });
        yield return Ins("Triangle Bass", k, i => { i.Wave = "triangle"; i.ReleaseMs = 30; });
        yield return Ins("Sub Bass", k, i => { i.Wave = "sine"; i.AttackMs = 5; i.ReleaseMs = 60; });
        yield return Ins("Pick Bass", k, i => { i.Wave = "bass"; i.DecayMs = 250; i.Sustain = 0.7; i.ReleaseMs = 50; });
        yield return FmNamed("FM Bass");
        yield return FmNamed("FM Slap Bass");

        // ---- effects
        yield return Ins("Laser", k, i => { i.Wave = "square"; i.Duty = 1; i.SlideSemisPerFrame = -2; i.DecayMs = 220; i.Sustain = 0; });
        yield return Ins("Riser", k, i => { i.Wave = "noise"; i.SlideSemisPerFrame = 0.25; i.AttackMs = 1200; i.ReleaseMs = 80; });
        yield return Ins("Blip", k, i => { i.Wave = "square"; i.Duty = 2; i.DecayMs = 70; i.Sustain = 0; i.ReleaseMs = 30; });

        // ---- drum kit: every drum has its own defaultNote, so a whole kit can share one polyphonic track
        yield return Drum("Kick", "kick", 60, i => i.ReleaseMs = 300);
        yield return Drum("Chip Kick", "triangle", 57, i => { i.SlideSemisPerFrame = -5; i.DecayMs = 110; i.Sustain = 0; });
        yield return FmDrum("FM Kick", 50);
        yield return Drum("Snare", "snare", 62, i => i.ReleaseMs = 300);
        yield return Drum("Chip Snare", "noise", 79, i => { i.DecayMs = 140; i.Sustain = 0; });
        yield return Drum("Clap", "clap", 63, i => i.ReleaseMs = 200);
        yield return Drum("Rim", "rim", 61, i => i.ReleaseMs = 100);
        yield return Drum("Hat", "hihat", 66, i => i.ReleaseMs = 100);
        yield return Drum("Open Hat", "openhat", 65, i => i.ReleaseMs = 300);
        yield return Drum("Chip Hat", "noise", 96, i => { i.DecayMs = 45; i.Sustain = 0; });
        yield return Drum("Tom Low", "tom", 53, i => i.ReleaseMs = 300);
        yield return Drum("Tom Mid", "tom", 58, i => i.ReleaseMs = 300);
        yield return Drum("Tom Hi", "tom", 64, i => i.ReleaseMs = 300);
        yield return FmDrum("FM Tom", 48);
        yield return Drum("Crash", "crash", 59, i => i.ReleaseMs = 800);
        yield return Drum("Ride", "noise", 91, i => { i.NoiseShort = true; i.DecayMs = 400; i.Sustain = 0; });
        yield return Drum("Shaker", "noise", 101, i => { i.AttackMs = 15; i.DecayMs = 40; i.Sustain = 0; });

        // ---- synth-feature presets (always appended after the classic instruments, so the ids above never change)
        foreach (var i in DxSet()) yield return i;
        foreach (var i in AnalogSet()) yield return i;
        foreach (var i in AnalogPolySet()) yield return i;
        foreach (var i in DrumMachineSet()) yield return i;
        foreach (var i in GmPercussionSet()) yield return i;
    }

    static ConsoleTemplate BuildStudio()
    {
        const int poly = 8;
        ChannelSpec T(string name, string role, string ins, int lo, int hi, double pan) =>
            new(name, "synth", role, ins, lo, hi, null, pan, poly);

        return new ConsoleTemplate
        {
            Id = StudioId, Name = "Chip Studio (polyphonic)", Chip = "Chip Studio hybrid synth (pulse / wavetable / FM / samples)", Era = "Studio", Year = 2026,
            Description = "Free-form, non-hardware console: 12 stereo tracks (a song can add more, up to 32), each up to 8 notes of polyphony (up to 32 per track when raised), and every track can play every instrument " +
                          "(chip pulse/triangle/saw/sine/noise, custom wavetables, 4-operator FM and sampled instruments incl. a full drum kit). Echo available.",
            Tips = "This console has no hardware limits: write real chords. Every track is polyphonic (8 voices): notes on a track may overlap or start together; " +
                   "only a note with the SAME pitch that overlaps an earlier one replaces/trims it. A 9th simultaneous note steals the voice whose note ended earliest (or the oldest held note); if more than 8 notes START on the same step, the highest extra ones are dropped. " +
                   "Any instrument works on any track - the generator comes from the instrument: 'fm' patch set = 4-op FM (operator envelopes; the instrument ADSR is ignored); " +
                   "'waveData' = custom wavetable (any length 2..256, values 0..15, or 0..31 / 0..255 if larger values are used); " +
                   "wave 'square'/'pulse' = pulse wave (duty index 0=12.5%, 1=25%, 2=50%, 3=75%, or pulseWidth in percent with pwmDepth/pwmRate for PWM; dutySeq works), 'pulse25', 'pulse12', " +
                   "'triangle', 'saw', 'sine', 'noise' (note pitch = brightness, noiseShort=true = metallic); any other wave name is a sample: " +
                   string.Join("/", SampleBank.Names.Where(n => SynthVoice.IsSampleWave(n))) + ". " +
                   "Sampled melodic instruments sound at the written note; drum samples sound natural around C4. " +
                   "Drums: each drum instrument has its own defaultNote (Kick 60, Rim 61, Snare 62, Clap 63, Tom Hi 64, Open Hat 65, Hat 66, Crash 59, Tom Mid 58, Tom Low 53, ...) - place each hit at its instrument's defaultNote " +
                   "with a per-note instrument override, so kick, snare and hats can sound together on the single Drums track. " +
                   "Arranging: lead melody on Lead (keep melody lines monophonic; add harmony or an echo on Lead 2), 3-5 note chords on Chords/Keys (rhythmic stabs) and Pad (long notes, slow-attack pad instruments), " +
                   "root notes on Bass (+ Sub an octave lower with 'Sub Bass'), broken chords with overlapping note lengths on Arp. Keep chord voicings between C3 and C5 and the bass below C3 to avoid mud. " +
                   "Loudness: big chords add up - use note volume 7-10 for chord tones and 12-15 for lead/bass/drums, or lower the track volume. " +
                   "The arpeggio-macro instruments (Arp Major/Minor/Octave) still give the classic chiptune one-note chord. Echo (echoEnabled) adds a short stereo delay; pan tracks for width. " +
                   "Synth features (this console only): instruments named 'DX ...' are DX7-style 6-operator FM patches (instrument.dx: 32 algorithms, operators[6] = OP1..OP6 with rates/levels/outputLevel/coarse/fine/detune...; note velocity makes them brighter); " +
                   "the analog presets (Analog Bass, Acid Bass, Juno Pad, Supersaw Lead, Sweep Pad, Filter Pluck, ...) use instrument.filter (lowpass/lowpass24/highpass/bandpass/notch with cutoffHz, resonance, envAmount + its own ADSR, keyTrack, LFO, drive), " +
                   "instrument.unison (voices/detuneCents/spread; wave 'supersaw'), subLevel and glideMs. " +
                   "Multi-oscillator patches (Mono Bass, Sync Sweep Lead, Prophet Brass, PWM Strings, Ring Bell, Drift Pad, ...) use instrument.analog: up to 3 oscillators (wave/octave/semitones/cents/level/pulseWidth), sync, ringLevel, noiseLevel, a pitch envelope and drift. " +
                   "Drum machines: the '808 ...' and '909 ...' instruments are synthesised kits (instrument.drum: type, style, tune, decay, tone, snap, drive, chokeGroup); they are one-shots with General MIDI default notes (kick 36, rim 37, snare 38, clap 39, hat 42, open hat 46, toms 41/45/48, crash 49, ride 51, cowbell 56), the closed hat chokes the open hat, and '808 Long Kick' played at other pitches is a tuned 808 bass. " +
                   "The 'GM ...' instruments are General MIDI hand percussion and extra cymbals (congas, bongos, timbales, agogo, cabasa, maracas, tambourine, triangle, guiro, cuica, whistles, wood blocks, vibraslap, splash, china, ride bell ...), each with its General MIDI key as default note. " +
                   "More tracks and voices: a studio song may add tracks beyond these 12 (channel.role names what an added track is for) and set channel.polyphony 1..32 on any track. " +
                   "Mixing: song.fx adds reverb, delay (tempo-synced, ping-pong), chorus, a master compressor and a look-ahead limiter (use the limiter for loud, clean mixes: it replaces the soft clipper); " +
                   "each track has reverbSend/delaySend/chorusSend, an optional eq, duck (sidechain: e.g. pad and bass ducked by the kick track) and automation lanes (volume, pan, cutoff, resonance, pitchBend, sends). " +
                   "When song.fx.delay or reverb is used, switch echoEnabled off. The example 'studio-synth' shows all of this.",
            Channels = new[]
            {
                T("Lead", "lead", "Square Lead", 24, 108, 0),
                T("Lead 2", "harmony", "Pulse Lead", 24, 108, 0.25),
                T("Chords", "chords", "Chip Keys", 12, 108, -0.3),
                T("Pad", "pad", "PWM Pad", 12, 108, 0.3),
                T("Keys", "keys", "FM E.Piano", 12, 108, -0.15),
                T("Arp", "arp", "Arp Pluck", 12, 120, 0.4),
                T("Bass", "bass", "Pulse Bass", 12, 84, 0),
                T("Sub", "sub", "Sub Bass", 12, 72, 0),
                T("FX", "fx", "Laser", 0, 127, -0.4),
                T("Drums", "drums", "Kick", 0, 127, 0),
                T("Drums 2", "drums2", "Hat", 0, 127, 0.2),
                T("Perc", "perc", "Shaker", 0, 127, -0.2),
            },
            LowpassHz = 16000, MasterGain = 0.13, Stereo = true, HasEcho = true, DefaultBpm = 120,
            VoiceFactory = (_, sr) => new SynthVoice(sr),
            SupportsSynthFeatures = true,
            InstrumentFactory = () => StudioSet().ToList(),
        };
    }

    // ------------------------------------------------------------------ catalog (consumed by the Python package and MCP clients)

    /// <summary>
    /// Machine-readable description of every console: {"version":2,"features":{...},"consoles":[{id,name,chip,era,year,description,tips,stereo,echo,
    /// synthFeatures,defaultBpm,channels:[{index,name,kind,role,defaultInstrument,minNote,maxNote,fixedPan,defaultPan,polyphony}],instruments:[...]}]}.
    /// "synthFeatures" tells whether the console implements the per-voice synth features; "features" describes them (see FeaturesJson).
    /// Instruments are the console's defaults exactly as they serialize in a project file, with the ids CreateSong assigns (1-based).
    /// </summary>
    public static string CatalogJson(bool indented = true)
    {
        var consoles = new JsonArray();
        foreach (var con in All)
        {
            var channels = new JsonArray();
            for (int i = 0; i < con.Channels.Length; i++)
            {
                var s = con.Channels[i];
                channels.Add(new JsonObject
                {
                    ["index"] = i,
                    ["name"] = s.Name,
                    ["kind"] = s.Kind,
                    ["role"] = s.Role,
                    ["defaultInstrument"] = s.DefaultInstrument,
                    ["minNote"] = s.MinNote,
                    ["maxNote"] = s.MaxNote,
                    ["fixedPan"] = s.FixedPan is double fp ? JsonValue.Create(fp) : null,
                    ["defaultPan"] = s.DefaultPan,
                    ["polyphony"] = s.Polyphony,
                });
            }
            var instruments = new JsonArray();
            foreach (var inst in con.CreateSong().Instruments)
                instruments.Add(JsonSerializer.SerializeToNode(inst, ProjectIO.Options));

            consoles.Add(new JsonObject
            {
                ["id"] = con.Id,
                ["name"] = con.Name,
                ["chip"] = con.Chip,
                ["era"] = con.Era,
                ["year"] = con.Year,
                ["description"] = con.Description,
                ["tips"] = con.Tips,
                ["stereo"] = con.Stereo,
                ["echo"] = con.HasEcho,
                ["synthFeatures"] = con.SupportsSynthFeatures,
                ["defaultBpm"] = con.DefaultBpm,
                ["channels"] = channels,
                ["instruments"] = instruments,
            });
        }
        var root = new JsonObject { ["version"] = 2, ["features"] = FeaturesJson(), ["consoles"] = consoles };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = indented, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }
}
