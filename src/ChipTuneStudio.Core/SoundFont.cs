using System.Text;

namespace ChipTuneStudio.Core;

/// <summary>One preset of a SoundFont, as listed by <see cref="SoundFont.Presets"/>.</summary>
public sealed record SfPreset(int Index, int Bank, int Program, string Name, int Zones)
{
    /// <summary>Bank 128 is the percussion bank: each key is its own drum.</summary>
    public bool IsDrumKit => Bank == 128;
}

/// <summary>
/// SoundFont 2 (.sf2) reader: lists the presets and turns a preset into studio instruments with embedded samples.
/// A melodic preset becomes ONE instrument (the key zone around a reference key - this engine has one sample per
/// instrument, not a key map); a percussion preset (bank 128) becomes one drum instrument per key. Of a stereo pair
/// the left (or mono) sample is used. Modulators, filters and LFOs of the SoundFont are not imported; the volume
/// envelope is mapped to the instrument ADSR. Compressed .sf3 files and the 24-bit extension are not supported.
/// </summary>
public sealed class SoundFont
{
    sealed class Zone { public readonly Dictionary<int, int> Gen = new(); }
    sealed class Hdr { public string Name = ""; public int Bag; public int Bank, Program; }
    sealed class SampleHdr { public string Name = ""; public long Start, End, LoopStart, LoopEnd; public int Rate, Pitch, Correction, Type; }

    const int GStartOfs = 0, GEndOfs = 1, GLoopStartOfs = 2, GLoopEndOfs = 3, GStartCoarse = 4, GEndCoarse = 12,
        GHold = 35, GAttack = 34, GDecay = 36, GSustain = 37, GRelease = 38, GInstrument = 41, GKeyRange = 43, GVelRange = 44,
        GLoopStartCoarse = 45, GLoopEndCoarse = 50, GCoarseTune = 51, GFineTune = 52, GSampleId = 53, GSampleModes = 54, GRootKey = 58;
    static readonly int[] Additive = { GAttack, GHold, GDecay, GSustain, GRelease, GCoarseTune, GFineTune };

    readonly byte[] _b;
    int _smplAt, _smplFrames;
    readonly List<Hdr> _presets = new(), _insts = new();
    readonly List<int[]> _pbag = new(), _ibag = new();
    readonly List<(int op, int amount)> _pgen = new(), _igen = new();
    readonly List<SampleHdr> _samples = new();

    public string Name { get; private set; } = "";
    public IReadOnlyList<SfPreset> Presets { get; private set; } = Array.Empty<SfPreset>();

    SoundFont(byte[] bytes) { _b = bytes; }

    static uint U32(byte[] b, int o) => (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24);
    static int U16(byte[] b, int o) => b[o] | b[o + 1] << 8;
    static bool Tag(byte[] b, int o, string t) => o >= 0 && o + 4 <= b.Length && b[o] == t[0] && b[o + 1] == t[1] && b[o + 2] == t[2] && b[o + 3] == t[3];
    static string Str(byte[] b, int o, int len)
    {
        int n = 0;
        while (n < len && o + n < b.Length && b[o + n] != 0) n++;
        return Encoding.Latin1.GetString(b, o, n).Trim();
    }

    /// <exception cref="InvalidDataException">Not a readable SoundFont 2 file.</exception>
    public static SoundFont Load(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > 1L << 30) throw new InvalidDataException("the SoundFont is larger than 1 GB");
        return Parse(File.ReadAllBytes(path));
    }

    /// <exception cref="InvalidDataException">Not a readable SoundFont 2 file.</exception>
    public static SoundFont Parse(byte[] bytes)
    {
        try { var sf = new SoundFont(bytes); sf.Read(); return sf; }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException("the SoundFont file is damaged or truncated");
        }
    }

    IEnumerable<(string id, int body, int size)> Chunks(int from, int to)
    {
        int pos = from;
        while (pos + 8 <= to)
        {
            long size = U32(_b, pos + 4);
            int body = pos + 8;
            if (size > to - body) size = to - body; // truncated file: use what is there
            yield return (Encoding.ASCII.GetString(_b, pos, 4), body, (int)size);
            pos = body + (int)size + (int)(size & 1);
        }
    }

    void Read()
    {
        var b = _b;
        if (b.Length < 12 || !Tag(b, 0, "RIFF") || !Tag(b, 8, "sfbk"))
            throw new InvalidDataException("not a SoundFont file (no RIFF / sfbk header)");
        bool pdta = false;
        foreach (var (id, body, size) in Chunks(12, b.Length))
        {
            if (id != "LIST" || size < 4) continue;
            string kind = Encoding.ASCII.GetString(b, body, 4);
            foreach (var (cid, cb, cs) in Chunks(body + 4, body + size))
            {
                if (kind == "INFO")
                {
                    if (cid == "ifil" && cs >= 4 && U16(b, cb) > 2)
                        throw new InvalidDataException($"SoundFont version {U16(b, cb)}.{U16(b, cb + 2)} is not supported (compressed .sf3 files cannot be read; use an .sf2 file)");
                    if (cid == "INAM") Name = Str(b, cb, cs);
                }
                else if (kind == "sdta") { if (cid == "smpl") { _smplAt = cb; _smplFrames = cs / 2; } }
                else if (kind == "pdta")
                {
                    pdta = true;
                    switch (cid)
                    {
                        case "phdr":
                            for (int o = cb; o + 38 <= cb + cs; o += 38)
                                _presets.Add(new Hdr { Name = Str(b, o, 20), Program = U16(b, o + 20), Bank = U16(b, o + 22), Bag = U16(b, o + 24) });
                            break;
                        case "inst":
                            for (int o = cb; o + 22 <= cb + cs; o += 22) _insts.Add(new Hdr { Name = Str(b, o, 20), Bag = U16(b, o + 20) });
                            break;
                        case "pbag": for (int o = cb; o + 4 <= cb + cs; o += 4) _pbag.Add(new[] { U16(b, o) }); break;
                        case "ibag": for (int o = cb; o + 4 <= cb + cs; o += 4) _ibag.Add(new[] { U16(b, o) }); break;
                        case "pgen": for (int o = cb; o + 4 <= cb + cs; o += 4) _pgen.Add((U16(b, o), U16(b, o + 2))); break;
                        case "igen": for (int o = cb; o + 4 <= cb + cs; o += 4) _igen.Add((U16(b, o), U16(b, o + 2))); break;
                        case "shdr":
                            for (int o = cb; o + 46 <= cb + cs; o += 46)
                                _samples.Add(new SampleHdr
                                {
                                    Name = Str(b, o, 20), Start = U32(b, o + 20), End = U32(b, o + 24), LoopStart = U32(b, o + 28), LoopEnd = U32(b, o + 32),
                                    Rate = (int)Math.Min(U32(b, o + 36), 1_000_000), Pitch = b[o + 40], Correction = (sbyte)b[o + 41], Type = U16(b, o + 44),
                                });
                            break;
                    }
                }
            }
        }
        if (!pdta || _presets.Count < 2) throw new InvalidDataException("the SoundFont has no presets (missing or empty 'pdta' data)");
        if (_smplFrames == 0) throw new InvalidDataException("the SoundFont has no sample data ('smpl' chunk missing)");
        if (_samples.Any(s => (s.Type & 0x10) != 0)) throw new InvalidDataException("the SoundFont uses compressed (Ogg Vorbis, .sf3) samples, which cannot be read; use an .sf2 file");
        var list = new List<SfPreset>();
        for (int i = 0; i + 1 < _presets.Count; i++) // the last record is the terminator
        {
            var p = _presets[i];
            list.Add(new SfPreset(i, p.Bank, p.Program, p.Name, Math.Max(0, _presets[i + 1].Bag - p.Bag)));
        }
        Presets = list.OrderBy(p => p.Bank).ThenBy(p => p.Program).ThenBy(p => p.Index).ToList();
    }

    static List<Zone> Zones(List<Hdr> hdrs, int index, List<int[]> bags, List<(int op, int amount)> gens)
    {
        var zones = new List<Zone>();
        if (index < 0 || index + 1 >= hdrs.Count) return zones;
        for (int bag = hdrs[index].Bag; bag < hdrs[index + 1].Bag && bag + 1 < bags.Count; bag++)
        {
            var z = new Zone();
            for (int g = bags[bag][0]; g < bags[bag + 1][0] && g < gens.Count; g++) z.Gen[gens[g].op] = gens[g].amount;
            zones.Add(z);
        }
        return zones;
    }

    static (int lo, int hi) Range(Zone z, int gen) => z.Gen.TryGetValue(gen, out int v) ? (v & 0xFF, v >> 8 & 0xFF) : (0, 127);
    static int Signed(int v) => (short)v;

    sealed class Layer
    {
        public SampleHdr Sample = null!;
        public int KeyLo, KeyHi, VelLo, VelHi;
        public Dictionary<int, int> Gen = new(); // instrument-level values with the preset-level offsets added
    }

    List<Layer> Layers(int presetIndex)
    {
        var layers = new List<Layer>();
        var pzones = Zones(_presets, presetIndex, _pbag, _pgen);
        Zone? pglobal = pzones.Count > 0 && !pzones[0].Gen.ContainsKey(GInstrument) ? pzones[0] : null;
        foreach (var pz in pzones)
        {
            if (!pz.Gen.TryGetValue(GInstrument, out int instIndex)) continue;
            var (pkLo, pkHi) = Range(pz.Gen.ContainsKey(GKeyRange) || pglobal == null ? pz : pglobal, GKeyRange);
            var (pvLo, pvHi) = Range(pz.Gen.ContainsKey(GVelRange) || pglobal == null ? pz : pglobal, GVelRange);
            var izones = Zones(_insts, instIndex, _ibag, _igen);
            Zone? iglobal = izones.Count > 0 && !izones[0].Gen.ContainsKey(GSampleId) ? izones[0] : null;
            foreach (var iz in izones)
            {
                if (!iz.Gen.TryGetValue(GSampleId, out int sid) || sid < 0 || sid >= _samples.Count - 1) continue;
                var gen = new Dictionary<int, int>();
                if (iglobal != null) foreach (var kv in iglobal.Gen) gen[kv.Key] = kv.Value;
                foreach (var kv in iz.Gen) gen[kv.Key] = kv.Value;
                foreach (int a in Additive)
                {
                    int add = pz.Gen.TryGetValue(a, out int pv) ? Signed(pv) : pglobal != null && pglobal.Gen.TryGetValue(a, out int gv) ? Signed(gv) : 0;
                    if (add == 0) continue;
                    int def = a is GAttack or GHold or GDecay or GRelease ? -12000 : 0;
                    gen[a] = (gen.TryGetValue(a, out int cur) ? Signed(cur) : def) + add & 0xFFFF;
                }
                var (ikLo, ikHi) = gen.TryGetValue(GKeyRange, out int kr) ? (kr & 0xFF, kr >> 8 & 0xFF) : (0, 127);
                var (ivLo, ivHi) = gen.TryGetValue(GVelRange, out int vr) ? (vr & 0xFF, vr >> 8 & 0xFF) : (0, 127);
                var l = new Layer
                {
                    Sample = _samples[sid], Gen = gen,
                    KeyLo = Math.Max(pkLo, ikLo), KeyHi = Math.Min(pkHi, ikHi), VelLo = Math.Max(pvLo, ivLo), VelHi = Math.Min(pvHi, ivHi),
                };
                if (l.KeyLo <= l.KeyHi && l.VelLo <= l.VelHi) layers.Add(l);
            }
        }
        return layers;
    }

    static int G(Layer l, int gen, int def) => l.Gen.TryGetValue(gen, out int v) ? Signed(v) : def;
    static double TimecentsMs(int tc) => tc <= -11900 ? 0 : 1000 * Math.Pow(2, Math.Clamp(tc, -12000, 8000) / 1200.0);

    Instrument Build(Layer l, string name, string kind, bool drum, int key, List<string> notes)
    {
        var s = l.Sample;
        long start = s.Start + G(l, GStartOfs, 0) + 32768L * G(l, GStartCoarse, 0);
        long end = s.End + G(l, GEndOfs, 0) + 32768L * G(l, GEndCoarse, 0);
        start = Math.Clamp(start, 0, _smplFrames); end = Math.Clamp(end, start, _smplFrames);
        if (end - start < 2) throw new InvalidDataException($"sample '{s.Name}' has no data");
        int n = (int)Math.Min(end - start, 4L * SampleData.MaxFrames);
        var mono = new float[n];
        int at = _smplAt + (int)start * 2;
        for (int i = 0; i < n; i++) mono[i] = (short)U16(_b, at + 2 * i) / 32768f;

        int ls = -1, le = 0;
        if ((G(l, GSampleModes, 0) & 1) == 1)
        {
            long a = s.LoopStart + G(l, GLoopStartOfs, 0) + 32768L * G(l, GLoopStartCoarse, 0) - start;
            long b = s.LoopEnd + G(l, GLoopEndOfs, 0) + 32768L * G(l, GLoopEndCoarse, 0) - start;
            if (a >= 0 && b - a >= 2 && b <= n) { ls = (int)a; le = (int)b; }
        }
        int root = G(l, GRootKey, -1);
        if (root < 0 || root > 127) root = s.Pitch <= 127 ? s.Pitch : 60;
        var local = new List<string>();
        var data = WavReader.ToSample(mono, Math.Max(SampleData.MinRate, s.Rate), s.Name, root, ls, le, normalize: false, trim: false, local);
        data.FineTuneCents = Math.Clamp(s.Correction + 100 * G(l, GCoarseTune, 0) + G(l, GFineTune, 0), -1200, 1200);
        foreach (var t in local) notes.Add($"{name}: {t}");

        double sustain = Math.Pow(10, -Math.Clamp(G(l, GSustain, 0), 0, 1440) / 200.0);
        var ins = new Instrument
        {
            Name = name, For = kind, Sample = data,
            AttackMs = (int)Math.Min(20000, Math.Round(TimecentsMs(G(l, GAttack, -12000)))),
            DecayMs = (int)Math.Min(60000, Math.Round(TimecentsMs(G(l, GHold, -12000)) + TimecentsMs(G(l, GDecay, -12000)))),
            Sustain = sustain < 0.01 ? 0 : Math.Round(sustain, 3),
            ReleaseMs = (int)Math.Clamp(Math.Round(TimecentsMs(G(l, GRelease, -12000))), 30, 20000),
        };
        if (ins.AttackMs < 3) ins.AttackMs = 0;
        if (ins.DecayMs < 3) { ins.DecayMs = 0; if (ins.Sustain < 1) ins.DecayMs = 1; }
        if (drum) { ins.DefaultNote = key; if (ls < 0) { ins.Sustain = 1; ins.DecayMs = 0; ins.ReleaseMs = Math.Max(ins.ReleaseMs, 300); } }
        return ins;
    }

    /// <summary>
    /// Instruments for one preset. Melodic preset: one instrument from the zone covering <paramref name="key"/> at
    /// velocity 100. Percussion preset (bank 128): one drum instrument per key (at most <paramref name="maxDrums"/>),
    /// each with defaultNote = its key. Ids are 0 - the caller assigns them.
    /// </summary>
    public List<Instrument> Import(SfPreset preset, string kind = "synth", int key = 60, int maxDrums = 64, List<string>? notes = null)
    {
        notes ??= new List<string>();
        var layers = Layers(preset.Index);
        if (layers.Count == 0) throw new InvalidDataException($"preset '{preset.Name}' has no playable sample zones");
        // of a stereo pair keep the left / mono sample
        static int Side(Layer l) => (l.Sample.Type & 2) != 0 ? 1 : 0;
        var result = new List<Instrument>();
        if (preset.IsDrumKit)
        {
            var seen = new HashSet<int>();
            foreach (var l in layers.Where(l => l.VelLo <= 100 && l.VelHi >= 100).OrderBy(l => l.KeyLo).ThenBy(Side).Concat(layers.OrderBy(l => l.KeyLo).ThenBy(Side)))
            {
                if (!seen.Add(l.KeyLo)) continue;
                if (result.Count >= maxDrums) { notes.Add($"{preset.Name}: only the first {maxDrums} drums were imported"); break; }
                try { result.Add(Build(l, $"{preset.Name} {(l.Sample.Name.Length > 0 ? l.Sample.Name : "key " + l.KeyLo)}", kind, true, l.KeyLo, notes)); }
                catch (InvalidDataException e) { notes.Add($"{preset.Name} key {l.KeyLo}: {e.Message}"); }
            }
            if (result.Count == 0) throw new InvalidDataException($"preset '{preset.Name}' has no playable drum samples");
            return result;
        }
        key = Math.Clamp(key, 0, 127);
        var pick = layers.Where(l => l.KeyLo <= key && l.KeyHi >= key).OrderBy(l => l.VelLo <= 100 && l.VelHi >= 100 ? 0 : 1).ThenBy(Side).FirstOrDefault()
                   ?? layers.OrderBy(l => key < l.KeyLo ? l.KeyLo - key : key - l.KeyHi).ThenBy(Side).First();
        if (layers.Select(l => (l.KeyLo, l.KeyHi)).Distinct().Count() > 1)
            notes.Add($"{preset.Name}: the preset has several key zones; only the one for keys {pick.KeyLo}..{pick.KeyHi} was imported (one sample per instrument)");
        result.Add(Build(pick, preset.Name, kind, false, key, notes));
        return result;
    }

    /// <summary>Find presets by name (case-insensitive, exact then prefix) or "bank:program".</summary>
    public SfPreset? Find(string spec)
    {
        spec = (spec ?? "").Trim();
        var parts = spec.Split(':');
        if (parts.Length == 2 && int.TryParse(parts[0], out int bank) && int.TryParse(parts[1], out int prog))
            return Presets.FirstOrDefault(p => p.Bank == bank && p.Program == prog);
        return Presets.FirstOrDefault(p => string.Equals(p.Name, spec, StringComparison.OrdinalIgnoreCase))
               ?? (spec.Length > 0 ? Presets.FirstOrDefault(p => p.Name.StartsWith(spec, StringComparison.OrdinalIgnoreCase)) : null);
    }
}
