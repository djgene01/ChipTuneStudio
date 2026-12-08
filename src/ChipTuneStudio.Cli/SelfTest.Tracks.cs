using ChipTuneStudio.Core;

namespace ChipTuneStudio.Cli;

// Checks of the studio console's added tracks, per-track voices, the General MIDI percussion set and the import of a
// full General MIDI file (many parts, the drum kit spread over one track per key).
static partial class SelfTest
{
    static void Vlq(List<byte> o, long v)
    {
        var stack = new Stack<byte>();
        stack.Push((byte)(v & 0x7F));
        while ((v >>= 7) > 0) stack.Push((byte)((v & 0x7F) | 0x80));
        o.AddRange(stack);
    }

    /// <summary>A MIDI track from events at absolute ticks.</summary>
    static byte[] Track(string? name, List<(long Tick, byte[] Data)> events)
    {
        var o = new List<byte>();
        if (name != null)
        {
            o.Add(0); o.AddRange(new byte[] { 0xFF, 0x03, (byte)name.Length });
            o.AddRange(name.Select(c => (byte)c));
        }
        long now = 0;
        foreach (var (tick, data) in events.OrderBy(e => e.Tick).ThenBy(e => (e.Data[0] & 0xF0) == 0x80 ? 0 : 1))
        {
            Vlq(o, tick - now); now = tick;
            o.AddRange(data);
        }
        o.AddRange(new byte[] { 0, 0xFF, 0x2F, 0 });
        return o.ToArray();
    }

    static void Hit(List<(long, byte[])> ev, int channel, long tick, long ticks, int key, int velocity)
    {
        ev.Add((tick, new[] { (byte)(0x90 | channel), (byte)key, (byte)velocity }));
        ev.Add((tick + ticks, new[] { (byte)(0x80 | channel), (byte)key, (byte)0 }));
    }

    public static readonly int[] BigFileDrumKeys = { 36, 38, 42, 46, 49, 51, 60, 61, 63, 68, 87, 88, 89, 91, 93 };

    /// <summary>
    /// A General MIDI file shaped like a real full-band export: 15 melodic parts on their own tracks and channels (one of
    /// them long 12-note chords), and the drum kit spread over 15 tracks - one per key, all on MIDI channel 10, including
    /// hand percussion and keys above the General MIDI range - with every drum struck together on the busy bars.
    /// </summary>
    public static byte[] MakeBigMidi(out int notes)
    {
        const int ppq = 480, bars = 16;
        long bar = ppq * 4;
        var tracks = new List<byte[]> { new byte[] { 0x00, 0xFF, 0x51, 0x03, 0x09, 0xBD, 0x4A, 0x00, 0xFF, 0x2F, 0x00 } }; // 638282 us = 94 bpm
        notes = 0;
        int[] programs = { 0, 4, 24, 33, 48, 52, 56, 61, 65, 73, 80, 89, 11, 105, 16 };
        string[] names = { "Piano", "E.Piano", "Guitar", "Bass", "Strings", "Choir", "Trumpet", "Brass", "Sax", "Flute", "Lead", "Pad", "Vibes", "Banjo", "" };
        int part = 0;
        for (int ch = 0; ch < 16; ch++)
        {
            if (ch == 9) continue;
            var ev = new List<(long, byte[])> { (0, new[] { (byte)(0xC0 | ch), (byte)programs[part] }) };
            for (int b = 0; b < bars; b++)
            {
                if (part == 0)
                {
                    // a held 12-note chord per bar, plus a quick figure on top of it
                    for (int k = 0; k < 12; k++) { Hit(ev, ch, b * bar, bar - 10, 36 + k * 4 + b % 3, 70 + k); notes++; }
                    for (int k = 0; k < 8; k++) { Hit(ev, ch, b * bar + k * ppq / 2 + 60, 100, 90 + k % 5, 100); notes++; }
                }
                else
                {
                    int root = part == 3 ? 30 : 48 + part * 2;
                    for (int k = 0; k < 8; k++) { Hit(ev, ch, b * bar + k * ppq / 2, ppq / 2 - 20, root + (k * 3 + b) % 12, 60 + (k * 7) % 60); notes++; }
                    if (part % 4 == 1)   // chords of four
                        for (int k = 0; k < 4; k++) { Hit(ev, ch, b * bar, bar / 2, root + 12 + k * 3, 80); notes++; }
                }
            }
            tracks.Add(Track(names[part].Length > 0 ? names[part] : null, ev));
            part++;
        }
        foreach (int key in BigFileDrumKeys)
        {
            var ev = new List<(long, byte[])>();
            for (int b = 0; b < bars; b++)
                for (int s = 0; s < 16; s++)
                {
                    bool busy = b % 4 == 3;                                    // every drum on every sixteenth
                    bool on = busy || key switch { 36 => s % 4 == 0, 38 => s % 8 == 4, 42 => s % 2 == 0, 46 => s % 8 == 6, 49 => s == 0, _ => (s + key) % 5 == 0 };
                    if (on) { Hit(ev, 9, b * bar + s * ppq / 4, 30, key, 50 + (s * 9 + key) % 77); notes++; }
                }
            tracks.Add(Track(Music.NoteName(key), ev));
        }
        return Smf(1, ppq, tracks.ToArray());
    }

    static void Tracks()
    {
        var studio = Consoles.Get(Consoles.StudioId);
        var nes = Consoles.Get("nes");

        // ---- model: a song without added tracks or overrides serialises as it always did
        var plain = ExampleSongs.Create(studio);
        string json = ProjectIO.ToJson(plain);
        Check(!json.Contains("\"polyphony\"") && !json.Contains("\"role\"") && plain.Channels.Count == 12 && studio.MaxChannels == 32 && nes.MaxChannels == nes.Channels.Length,
            "tracks: a 12-channel studio song writes no role / polyphony fields; classic consoles keep their channel count");
        var classic = ExampleSongs.Create(nes);
        Check(!ProjectIO.ToJson(classic).Contains("\"polyphony\""), "tracks: classic console projects are unchanged");

        // ---- add / remove
        var s = studio.CreateSong("t");
        s.EchoEnabled = false; s.LengthSteps = 32;
        int at = TrackOps.Add(s, studio, "Strings", s.FindInstrument("Strings")!.Id, "pad", 12);
        int at2 = TrackOps.Add(s, studio, "Strings");
        Check(at == 12 && at2 == 13 && s.Channels[13].Name == "Strings 2" && studio.SpecOf(s, 12).Polyphony == 12 && studio.SpecOf(s, 12).Role == "pad" && studio.SpecOf(s, 13).Polyphony == 8 && studio.SpecOf(s, 13).Kind == "synth",
            "tracks: added tracks get a unique name, their role and their voices");
        s.Channels[13].Duck = new DuckSettings { Source = 12 };
        s.Channels[0].Duck = new DuckSettings { Source = 13 };
        for (int k = 0; k < 12; k++) s.Channels[12].Notes.Add(new Note { Step = 0, Length = 8, Pitch = 48 + k * 2, Volume = 10 });
        var with = Renderer.Render(s, studio, 0, -1, 0.5);
        var without = Renderer.Render(Mute(s, 12), studio, 0, -1, 0.5);
        Check(with.All(float.IsFinite) && Renderer.Measure(with).Rms > 0.01 && Renderer.Measure(without).Rms < 1e-6, "tracks: an added track is rendered");
        var back = ProjectIO.FromJson(ProjectIO.ToJson(s));
        Check(back.Channels.Count == 14 && back.Channels[12].Polyphony == 12 && back.Channels[12].Role == "pad" && with.AsSpan().SequenceEqual(Renderer.Render(back, studio, 0, -1, 0.5)),
            "tracks: added tracks and voices survive a JSON round trip unchanged");
        string? err = null;
        try { TrackOps.Remove(s, studio, 3); } catch (ArgumentException e) { err = e.Message; }
        Check(err != null && err.Contains("cannot be removed"), "tracks: the console's own channels cannot be removed");
        TrackOps.Remove(s, studio, 12);
        Check(s.Channels.Count == 13 && s.Channels[12].Name == "Strings 2" && s.Channels[12].Duck == null && s.Channels[0].Duck!.Source == 12, "tracks: removing a track fixes the sidechain sources that pointed past it");
        err = null;
        try { TrackOps.Add(classic, nes, "x"); } catch (ArgumentException e) { err = e.Message; }
        Check(err != null && err.Contains("studio console"), "tracks: adding a track on a classic console is refused with a clear message");
        var full = studio.CreateSong("full");
        while (full.Channels.Count < studio.MaxChannels) TrackOps.Add(full, studio);
        err = null;
        try { TrackOps.Add(full, studio); } catch (ArgumentException e) { err = e.Message; }
        Check(full.Channels.Count == 32 && err != null && err.Contains("at most 32"), "tracks: the studio console stops at 32 tracks");

        // ---- voices: 1 = one note at a time, 32 = big chords without dropped notes
        Song Chord(int? voices, int notes)
        {
            var c = studio.CreateSong("v");
            c.EchoEnabled = false; c.LengthSteps = 16;
            c.Channels[0].Instrument = c.FindInstrument("Sub Bass")!.Id;
            if (voices != null) TrackOps.SetPolyphony(c, studio, 0, voices);
            for (int k = 0; k < notes; k++) c.Channels[0].Notes.Add(new Note { Step = 0, Length = 8, Pitch = 40 + k * 2, Volume = 8 });
            return c;
        }
        double p8 = PowerAt(Mono(Chord(null, 20)), Music.Freq(40 + 19 * 2), 0.1, 0.4), p32 = PowerAt(Mono(Chord(32, 20)), Music.Freq(40 + 19 * 2), 0.1, 0.4);
        double low1 = PowerAt(Mono(Chord(1, 2)), Music.Freq(40), 0.1, 0.4), low2 = PowerAt(Mono(Chord(null, 2)), Music.Freq(40), 0.1, 0.4);
        Check(p32 > 50 * p8, "tracks: with 32 voices the 20th note of a chord sounds; with the usual 8 it is dropped");
        Check(Chord(null, 2).Channels[0].Polyphony == null && low2 > 1e-7 && low1 > 1e-7, "tracks: a 1-voice track still plays (and 8 voices is the default)");
        Check(studio.SpecOf(Chord(8, 1), 0).Polyphony == 8 && Chord(8, 1).Channels[0].Polyphony == null, "tracks: setting the usual voice count stores nothing");
        var ignored = ExampleSongs.Create(nes);
        ignored.Channels[0].Polyphony = 16;
        Check(nes.SpecOf(ignored, 0).Polyphony == 1, "tracks: a voices override is ignored on a classic console");

        // ---- General MIDI percussion set
        var all = studio.CreateSong().Instruments;
        Check(all[140].Name == "909 Ride" && all[140].Id == 141 && all.Count(Midi.IsGmPercussion) >= 30, $"gm: the percussion set follows the existing 141 instruments ({all.Count(Midi.IsGmPercussion)} sounds, ids {all.First(Midi.IsGmPercussion).Id}..{all.Last(Midi.IsGmPercussion).Id})");
        var missing = new List<int>();
        var probe = MidiFile.Read(MakeKeysMidi());
        foreach (string kit in new[] { "default", "808", "909" })
        {
            var song = Midi.Import(probe, new MidiImportOptions { Kit = kit }, out var kr);
            if (kr.NotesDropped != 0 || kr.NotesImported != kr.NotesInFile) missing.Add(kr.NotesDropped);
            var sounds = song.Channels.SelectMany(c => c.Notes).Select(n => (n.Instrument, n.Pitch)).Distinct().Count();
            if (sounds < 50) missing.Add(-sounds);
        }
        Check(missing.Count == 0, "gm: every percussion key 27..87 maps to a sound in the default, 808 and 909 kits" + (missing.Count > 0 ? ": " + string.Join(",", missing) : ""));
        bool keysOk = Enumerable.Range(27, 61).All(k => Midi.GmPercussionName(k) is not { } n || all.Any(i => i.Name == n));
        Check(keysOk, "gm: every instrument the key table names exists");
        var nesKeys = Midi.Import(probe, new MidiImportOptions { ConsoleId = "nes" }, out var nr);
        Check(ProjectIO.FindProblem(nesKeys) == null && nr.NotesImported > 30 && nr.NotesImported + nr.NotesDropped == nr.NotesInFile, $"gm: on nes the keys fall back to the nearest drum ({nr.NotesImported} of {nr.NotesInFile})");

        // ---- the full file
        var bytes = MakeBigMidi(out int count);
        var file = MidiFile.Read(bytes);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var big = Midi.Import(file, null, out var rep);
        long importMs = sw.ElapsedMilliseconds;
        Check(file.Notes.Count == count && rep.NotesImported == count && rep.NotesDropped == 0 && rep.Parts.All(p => p.Channel != null),
            $"midi full: {rep.NotesImported} of {count} notes imported, {rep.NotesDropped} dropped, {rep.Parts.Count(p => p.Channel == null)} parts left out ({importMs} ms)");
        var drums = rep.Parts.Single(p => p.MidiChannel == 10);
        Check(rep.Parts.Count == 16 && drums.MergedTracks == BigFileDrumKeys.Length && drums.TrackName.Contains("15 tracks") && rep.TracksAdded > 0 && big.Channels.Count > 12 && big.Channels.Count <= 32,
            $"midi full: the 15 drum tracks are one part; {rep.TracksAdded} tracks were added ({big.Channels.Count} in all)");
        Check(rep.Warnings.Any(w => w.Contains("outside the General MIDI percussion range") && w.Contains("88") && w.Contains("93")) && !rep.Warnings.Any(w => w.Contains("left out")),
            "midi full: keys above the General MIDI range are played an octave lower and reported, nothing is left out");
        var piano = rep.Parts.First(p => p.TrackName == "Piano");
        int pianoAt = big.Channels.FindIndex(c => c.Name == piano.Channel);
        Check(pianoAt >= 0 && studio.SpecOf(big, pianoAt).Polyphony >= 12 && big.Channels.Where((c, i) => studio.SpecOf(big, i).Role.StartsWith("drum") || studio.SpecOf(big, i).Role.StartsWith("perc")).Max(c => c.Polyphony ?? 8) >= 12,
            $"midi full: voices were raised where needed (piano {studio.SpecOf(big, Math.Max(0, pianoAt)).Polyphony})");
        Check(ProjectIO.FindProblem(big) == null && SynthFeatures.FindWarnings(big, studio).Count == 0, "midi full: the imported song has no problems or warnings");
        sw.Restart();
        var audio = Renderer.Render(big, studio, 0, -1, 1);
        long renderMs = sw.ElapsedMilliseconds;
        double seconds = audio.Length / 2.0 / Renderer.SampleRate;
        Check(audio.All(float.IsFinite) && Renderer.Measure(audio).Rms > 0.01 && seconds * 1000 / Math.Max(1, renderMs) >= 2,
            $"midi full: {big.Channels.Count} tracks render {seconds * 1000 / Math.Max(1, renderMs):0.0}x faster than real time ({renderMs} ms for {seconds:0.0} s)");
        Check(audio.AsSpan().SequenceEqual(Renderer.Render(ProjectIO.FromJson(ProjectIO.ToJson(big)), studio, 0, -1, 1)), "midi full: the imported song survives a JSON round trip unchanged");

        // export -> import keeps the tracks and the notes
        var again = Midi.Import(MidiFile.Read(Midi.Export(big, studio, out var er)), new MidiImportOptions { StepsPerBeat = big.StepsPerBeat }, out var rr);
        int melodic = big.Channels.Where((c, i) => !studio.SpecOf(big, i).Role.StartsWith("drum") && !studio.SpecOf(big, i).Role.StartsWith("perc")).Sum(c => c.Notes.Count);
        Check(er.Notes == count && rr.NotesDropped == 0 && rr.NotesImported == count && again.Channels.Count(c => c.Notes.Count > 0) == big.Channels.Count(c => c.Notes.Count > 0),
            $"midi full: export -> import keeps all {count} notes on {again.Channels.Count(c => c.Notes.Count > 0)} tracks ({melodic} melodic)");

        // the same file on a classic console: honest report, nothing invented
        var onNes = Midi.Import(file, new MidiImportOptions { ConsoleId = "nes" }, out var nesRep);
        Check(onNes.Channels.Count == nes.Channels.Length && nesRep.NotesDropped > 0 && nesRep.NotesImported + nesRep.NotesDropped == count && nesRep.Parts.Count(p => p.Channel == null) >= 10 && nesRep.Warnings.Any(w => w.Contains("did not fit")),
            $"midi full: on nes {nesRep.NotesImported} of {count} notes fit and the report says what was left out");
    }

    static Song Mute(Song s, int channel)
    {
        var c = ProjectIO.Clone(s);
        c.Channels[channel].Muted = true;
        return c;
    }

    /// <summary>One hit of every percussion key 27..87 on MIDI channel 10, a beat apart.</summary>
    static byte[] MakeKeysMidi()
    {
        var ev = new List<(long, byte[])>();
        for (int key = 27; key <= 87; key++) Hit(ev, 9, (key - 27) * 480L, 60, key, 100);
        return Smf(1, 480, new byte[] { 0x00, 0xFF, 0x51, 0x03, 0x07, 0xA1, 0x20, 0x00, 0xFF, 0x2F, 0x00 }, Track("kit", ev));
    }
}
