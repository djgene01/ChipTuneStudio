using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using ChipTuneStudio.App.Audio;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App.Mcp;

// The tools for the synth engine: effects, sends / ducking / EQ, automation, nested instrument patches,
// mix analysis and DX7 SysEx import / export.
public sealed partial class StudioTools
{
    // results are JSON text for a model to read: keep apostrophes, <, > and non-ASCII characters as they are instead of XXXX escapes
    static readonly JsonSerializerOptions Pretty = new(ProjectIO.Options) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly JsonSerializerOptions Compact = new(Pretty) { WriteIndented = false };

    /// <summary>The catalog's "features" block: every synth field with its range, and the 32 DX algorithms.</summary>
    static readonly Lazy<JsonNode?> SynthReference = new(() =>
    {
        try { return JsonNode.Parse(Consoles.CatalogJson(false))?["features"]?.DeepClone(); }
        catch { return null; }
    });

    static JsonObject ToNode<T>(T value) => JsonSerializer.SerializeToNode(value, ProjectIO.Options)!.AsObject();

    static T FromNode<T>(JsonObject node, string what)
    {
        try { return node.Deserialize<T>(ProjectIO.Options) ?? throw new ArgumentException($"{what} is empty"); }
        catch (JsonException ex) { throw new ArgumentException($"{what} has a value of the wrong type: {ex.Message}"); }
    }

    /// <summary>chip / dx / analog / drums: a quick way to tell the instrument kinds of the studio console apart.</summary>
    public static string Family(Instrument i)
    {
        if (i.Dx != null) return "dx";
        if (i.Drum != null) return "drums";
        if (i.Sample != null && i.Analog == null) return i.DefaultNote != null ? "drums" : "sample";
        if (i.Analog != null || i.Filter != null || i.Unison != null || i.SubLevel > 0 || string.Equals(i.Wave, "supersaw", StringComparison.OrdinalIgnoreCase)) return "analog";
        if (i.DefaultNote != null || i.For is "noise" or "dpcm" or "drums") return "drums";
        return "chip";
    }

    // ------------------------------------------------------------------ JSON merge patch

    /// <summary>
    /// RFC 7386 style merge: objects merge field by field, null removes a field, everything else replaces.
    /// Keys match case-insensitively. An array may be patched element-wise with an object keyed by 1-based position
    /// ({"operators": {"2": {...}}}).
    /// </summary>
    static void MergePatch(JsonObject target, JsonObject patch)
    {
        foreach (var kv in patch.ToList())
        {
            string key = target.Select(t => t.Key).FirstOrDefault(k => string.Equals(k, kv.Key, StringComparison.OrdinalIgnoreCase))
                         ?? (kv.Key.Length > 0 ? char.ToLowerInvariant(kv.Key[0]) + kv.Key[1..] : kv.Key);
            if (kv.Value is null) { target.Remove(key); continue; }
            if (kv.Value is JsonObject po)
            {
                bool numbered = po.Count > 0 && po.All(p => int.TryParse(p.Key, out _));
                if (target[key] is JsonArray ta && numbered)
                {
                    foreach (var el in po)
                    {
                        int n = int.Parse(el.Key);
                        if (n < 1 || n > ta.Count) throw new ArgumentException($"'{key}' has no element {n} (it has {ta.Count}; numbering starts at 1)");
                        if (el.Value is JsonObject eo && ta[n - 1] is JsonObject teo) MergePatch(teo, eo);
                        else ta[n - 1] = el.Value?.DeepClone();
                    }
                    continue;
                }
                if (numbered)
                    throw new ArgumentException($"'{key}': the {{\"N\": {{...}}}} form edits element N of an existing list, but there is no '{key}' list yet - give the whole list as an array");
                if (target[key] is not JsonObject to) target[key] = to = new JsonObject();
                MergePatch(to, po);
                continue;
            }
            target[key] = kv.Value.DeepClone();
        }
    }

    /// <summary>Report patch keys that are not fields of <paramref name="type"/> (a typo would otherwise be dropped silently).</summary>
    static void CheckKeys(Type type, JsonObject patch, string prefix, List<string> warnings)
    {
        var props = type.GetProperties().Where(p => p.CanWrite).ToList();
        foreach (var kv in patch)
        {
            var prop = props.FirstOrDefault(p => string.Equals(p.Name, kv.Key, StringComparison.OrdinalIgnoreCase));
            if (prop == null)
            {
                warnings.Add($"unknown field '{prefix}{kv.Key}' was ignored (fields: {string.Join(", ", props.Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]))})");
                continue;
            }
            var pt = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
            Type? element = pt.IsArray ? pt.GetElementType() : pt.IsGenericType && pt.GetGenericTypeDefinition() == typeof(List<>) ? pt.GetGenericArguments()[0] : null;
            bool IsModel(Type? t) => t is { IsClass: true } && t != typeof(string) && t.Namespace == typeof(Song).Namespace;
            if (kv.Value is JsonObject o)
            {
                if (IsModel(pt)) CheckKeys(pt, o, prefix + kv.Key + ".", warnings);
                else if (IsModel(element))
                    foreach (var el in o)
                        if (el.Value is JsonObject eo) CheckKeys(element!, eo, $"{prefix}{kv.Key}[{el.Key}].", warnings);
            }
            else if (kv.Value is JsonArray arr && IsModel(element))
                for (int i = 0; i < arr.Count; i++)
                    if (arr[i] is JsonObject eo) CheckKeys(element!, eo, $"{prefix}{kv.Key}[{i + 1}].", warnings);
        }
    }

    /// <summary>Engine notes (SynthFeatures.FindWarnings) that concern one thing, e.g. "channel 3:" or "instrument 90 ".</summary>
    List<string> EngineNotes(string startsWith) =>
        SynthFeatures.FindWarnings(Song, Con).Where(w => w.StartsWith(startsWith, StringComparison.Ordinal)).ToList();

    // ------------------------------------------------------------------ instruments

    object ListInstruments(JsonObject a)
    {
        IEnumerable<Instrument> list = Song.Instruments;
        if (a["id"] != null)
        {
            int id = InstrumentId(a["id"]) ?? throw new ArgumentException("'id' must be an instrument id or name");
            list = list.Where(i => i.Id == id);
        }
        if (Str(a, "family") is { } fam)
        {
            fam = fam.Trim().ToLowerInvariant();
            if (fam is not ("chip" or "dx" or "analog" or "drums" or "sample")) throw new ArgumentException("family must be chip, dx, analog, drums or sample");
            list = list.Where(i => Family(i) == fam);
        }
        var arr = new JsonArray();
        bool brief = Bool(a, "brief") == true;
        foreach (var i in list)
        {
            JsonObject node;
            if (brief)
            {
                node = new JsonObject { ["id"] = i.Id, ["name"] = i.Name, ["for"] = i.For, ["family"] = Family(i) };
                if (i.DefaultNote is { } dn) node["defaultNote"] = dn;
            }
            else
            {
                node = Shown(i);
                node["family"] = Family(i);
            }
            arr.Add(node);
        }
        // compact JSON: a DX patch written one number per line would be thousands of lines
        return arr.ToJsonString(Compact);
    }

    object UpsertInstrument(JsonObject a)
    {
        if (a["instrument"] is not JsonObject patch) throw new ArgumentException("'instrument' must be an object");
        var warnings = new List<string>();
        StripSampleDisplay(patch);
        CheckKeys(typeof(Instrument), patch, "", warnings);
        Instrument result;
        int idx = -1;
        if (Int(patch, "id") is { } id)
        {
            idx = Song.Instruments.FindIndex(i => i.Id == id);
            if (idx < 0) throw new ArgumentException($"No instrument with id {id}");
            var merged = ToNode(Song.Instruments[idx]);
            MergePatch(merged, patch);
            result = FromNode<Instrument>(merged, "The instrument");
            result.Id = id;
        }
        else
        {
            var fresh = new JsonObject();
            MergePatch(fresh, patch);
            result = FromNode<Instrument>(fresh, "The instrument");
            if (string.IsNullOrWhiteSpace(result.Name)) throw new ArgumentException("A new instrument needs a name");
            result.Id = Song.Instruments.Count == 0 ? 1 : Song.Instruments.Max(i => i.Id) + 1;
        }
        if (result.Fm is { Operators: null }) throw new ArgumentException("fm.operators must be an array");
        if (result.Dx is { Operators: null }) throw new ArgumentException("dx.operators must be an array of 6 operators");
        if (result.Analog is { Oscillators: null }) throw new ArgumentException("analog.oscillators must be an array of 1..3 oscillators");
        if (result.Sample is { } smp && string.IsNullOrEmpty(smp.Data))
            throw new ArgumentException("sample.data is missing: use import_sample / import_soundfont to give an instrument a sample (\"sample\":null removes one)");
        if (result.Sample is { } smp2 && smp2.Frames > 0 == false && smp2.Problem() is { } sp) throw new ArgumentException(sp);
        if (SongValidator.RepairInstrument(result))
            warnings.Add("out-of-range filter / unison / subLevel / glideMs / dx / analog / drum / fm operator wave values were clamped to their ranges (see the tool description)");
        var replaced = idx >= 0 ? Song.Instruments[idx] : null;
        if (idx >= 0) Song.Instruments[idx] = result; else Song.Instruments.Add(result);
        if (result.Sample != null)
            CheckSampleBudget(() => { if (replaced != null) Song.Instruments[idx] = replaced; else Song.Instruments.Remove(result); });
        _w.SongEdited();
        warnings.AddRange(EngineNotes($"instrument {result.Id} "));
        var node = Shown(result);
        node["family"] = Family(result);
        if (warnings.Count > 0) node["warnings"] = new JsonArray(warnings.Select(w => (JsonNode?)w).ToArray());
        return node.ToJsonString(Compact);
    }

    // ------------------------------------------------------------------ channel mixer

    object ChannelMixView(int ci, List<string> warnings)
    {
        var ch = Song.Channels[ci];
        return new
        {
            index = ci, name = ch.Name, instrument = Song.FindInstrument(ch.Instrument)?.ToString(), volume = ch.Volume, pan = ch.Pan, muted = ch.Muted,
            reverbSend = ch.ReverbSend, delaySend = ch.DelaySend, chorusSend = ch.ChorusSend,
            duck = ch.Duck == null ? null : new
            {
                source = ch.Duck.Source,
                sourceName = ch.Duck.Source >= 0 && ch.Duck.Source < Song.Channels.Count ? Song.Channels[ch.Duck.Source].Name : null,
                depth = ch.Duck.Depth, attackMs = ch.Duck.AttackMs, releaseMs = ch.Duck.ReleaseMs,
            },
            eq = ch.Eq,
            automation = ch.Automation is { Count: > 0 } lanes ? lanes.Select(l => l.Param) : null,
            warnings = warnings.Count > 0 ? warnings : null,
        };
    }

    object SetChannel(JsonObject a)
    {
        int ci = ChannelIndex(a);
        var ch = Song.Channels[ci];
        var warnings = new List<string>();

        // parse everything first, so a bad argument leaves the channel untouched
        int? instrument = InstrumentId(a["instrument"]);
        double? Level(string key)
        {
            if (!a.ContainsKey(key) || a[key] is null) return null;
            double v = Num(a, key) ?? throw new ArgumentException($"'{key}' must be a number 0..1");
            if (v < 0 || v > 1) warnings.Add($"{key} {v} was clamped to 0..1");
            return Math.Clamp(v, 0, 1);
        }
        double? rev = Level("reverbSend"), dly = Level("delaySend"), cho = Level("chorusSend");

        DuckSettings? duck = ch.Duck;
        if (a.ContainsKey("duck"))
        {
            if (a["duck"] is null) duck = null;
            else if (a["duck"] is JsonObject d)
            {
                var p = d.DeepClone().AsObject();
                string? srcKey = p.Select(k => k.Key).FirstOrDefault(k => string.Equals(k, "source", StringComparison.OrdinalIgnoreCase));
                if (srcKey != null)
                {
                    int src = ChannelIndex(p, srcKey);
                    if (src == ci) throw new ArgumentException($"duck.source must be another channel than '{ch.Name}' itself (the channel that triggers the ducking, e.g. the kick / drum track)");
                    p[srcKey] = src;
                }
                else if (ch.Duck == null)
                    throw new ArgumentException("duck.source is required: the name or index of the channel that triggers the ducking (e.g. the kick / drum track)");
                CheckKeys(typeof(DuckSettings), p, "duck.", warnings);
                var node = ch.Duck != null ? ToNode(ch.Duck) : new JsonObject();
                MergePatch(node, p);
                duck = FromNode<DuckSettings>(node, "duck");
            }
            else throw new ArgumentException("'duck' must be an object {source, depth, attackMs, releaseMs} or null");
        }

        ChannelEq? eq = ch.Eq;
        if (a.ContainsKey("eq"))
        {
            if (a["eq"] is null) eq = null;
            else if (a["eq"] is JsonObject e)
            {
                CheckKeys(typeof(ChannelEq), e, "eq.", warnings);
                var node = ch.Eq != null ? ToNode(ch.Eq) : new JsonObject();
                MergePatch(node, e);
                eq = FromNode<ChannelEq>(node, "eq");
            }
            else throw new ArgumentException("'eq' must be an object {lowCutHz, highCutHz, lowShelfDb, highShelfDb, lowShelfHz, highShelfHz} or null");
        }
        double? volume = Num(a, "volume"), pan = Num(a, "pan");

        if (instrument is { } id) ch.Instrument = id;
        if (volume is { } v2) ch.Volume = Math.Clamp(v2, 0, SongValidator.MaxChannelVolume);
        if (pan is { } p2) ch.Pan = Math.Clamp(p2, -1, 1);
        if (Bool(a, "muted") is { } m) ch.Muted = m;
        if (a.ContainsKey("polyphony")) TrackOps.SetPolyphony(Song, Con, ci, Int(a, "polyphony"));
        if (Str(a, "name") is { } newName && newName.Trim().Length > 0 && !string.Equals(newName.Trim(), ch.Name, StringComparison.Ordinal))
        {
            if (Song.Channels.Any(o => !ReferenceEquals(o, ch) && string.Equals(o.Name, newName.Trim(), StringComparison.OrdinalIgnoreCase))) throw new ArgumentException($"Another channel is already called '{newName.Trim()}'");
            ch.Name = newName.Trim().Length > 32 ? newName.Trim()[..32] : newName.Trim();
        }
        if (rev is { } r) ch.ReverbSend = r;
        if (dly is { } dl) ch.DelaySend = dl;
        if (cho is { } c) ch.ChorusSend = c;
        ch.Duck = duck;
        ch.Eq = eq;
        if (SongValidator.RepairChannelExtras(ch)) warnings.Add("out-of-range duck / eq values were clamped to their ranges (see the tool description)");
        _w.SongEdited();
        foreach (string w in EngineNotes($"channel {ci}:"))
        {
            // point at the fix for the most common one
            string hint = w.Contains("Send is set but") ? " - create the effect with set_effects (e.g. {\"" + (w.Contains("reverbSend") ? "reverb" : w.Contains("delaySend") ? "delay" : "chorus") + "\":{}})" : "";
            warnings.Add(w + hint);
        }
        return ChannelMixView(ci, warnings);
    }

    // ------------------------------------------------------------------ effects

    static readonly (string Key, Type Type)[] FxKinds =
    {
        ("reverb", typeof(ReverbSettings)), ("delay", typeof(DelaySettings)), ("chorus", typeof(ChorusSettings)),
        ("compressor", typeof(CompressorSettings)), ("limiter", typeof(LimiterSettings)),
    };

    static readonly string[] FxPresetNames = { "none", "master", "room", "hall", "echo", "space", "club" };

    static SongFx? FxPreset(string name) => name.Trim().ToLowerInvariant() switch
    {
        "none" or "off" => null,
        "master" => new SongFx { Compressor = new(), Limiter = new() },
        "room" => new SongFx { Reverb = new() { Size = 0.35, DecaySeconds = 0.9, Damping = 0.55, PreDelayMs = 5, Level = 0.4 }, Limiter = new() },
        "hall" => new SongFx { Reverb = new() { Size = 0.8, DecaySeconds = 3.2, Damping = 0.45, PreDelayMs = 25, Level = 0.5 }, Limiter = new() },
        "echo" => new SongFx { Delay = new() { TimeSteps = 3, Feedback = 0.45, PingPong = true, Level = 0.55 }, Reverb = new() { Size = 0.4, DecaySeconds = 1.2, Level = 0.3 }, Limiter = new() },
        "space" => new SongFx
        {
            Reverb = new() { Size = 0.92, DecaySeconds = 5.5, Damping = 0.35, PreDelayMs = 35, Level = 0.6 },
            Delay = new() { TimeSteps = 3, Feedback = 0.5, PingPong = true, Level = 0.5 },
            Chorus = new() { RateHz = 0.4, DepthMs = 4, Voices = 3, Level = 0.7 },
            Limiter = new(),
        },
        "club" => new SongFx
        {
            Reverb = new() { Size = 0.45, DecaySeconds = 1.3, Damping = 0.6, Level = 0.35 },
            Delay = new() { TimeSteps = 2, Feedback = 0.35, PingPong = true, Level = 0.4 },
            Compressor = new() { ThresholdDb = -16, Ratio = 4, AttackMs = 10, ReleaseMs = 150, MakeupDb = 2 },
            Limiter = new(),
        },
        _ => throw new ArgumentException($"Unknown preset '{name}'. Presets: {string.Join(", ", FxPresetNames)}"),
    };

    object EffectsView(List<string> warnings)
    {
        var fx = Song.Fx;
        var hints = new List<string>(warnings);
        void Unused(bool on, Func<Channel, double> send, string name, string key)
        {
            if (on && !Song.Channels.Any(c => send(c) > 0) && !Song.Channels.Any(c => c.Automation?.Any(l => string.Equals(l.Param, key, StringComparison.OrdinalIgnoreCase)) == true))
                hints.Add($"the {name} is on but no channel sends to it yet: set_channel {{\"channel\":...,\"{key}\":0.3}}");
        }
        Unused(fx?.Reverb is { Enabled: true }, c => c.ReverbSend, "reverb", "reverbSend");
        Unused(fx?.Delay is { Enabled: true }, c => c.DelaySend, "delay", "delaySend");
        Unused(fx?.Chorus is { Enabled: true }, c => c.ChorusSend, "chorus", "chorusSend");
        hints.AddRange(SynthFeatures.FindWarnings(Song, Con).Where(w => w.Contains("Send is set but")));
        return new Dictionary<string, object?>
        {
            ["fx"] = fx, // null = classic signal path (no effects, tanh soft clipper at the output)
            ["limiterMode"] = fx?.Limiter is { Enabled: true } ? "lookahead" : "tanh",
            ["sends"] = Song.Channels.Select((c, i) => (c, i)).Where(x => x.c.ReverbSend > 0 || x.c.DelaySend > 0 || x.c.ChorusSend > 0)
                .Select(x => new { index = x.i, name = x.c.Name, reverbSend = x.c.ReverbSend, delaySend = x.c.DelaySend, chorusSend = x.c.ChorusSend }),
            ["presets"] = FxPresetNames,
            ["warnings"] = hints,
        };
    }

    object SetEffects(JsonObject a)
    {
        var warnings = new List<string>();
        JsonObject fx = Song.Fx != null ? ToNode(Song.Fx) : new JsonObject();
        if (a.ContainsKey("preset") && a["preset"] != null)
        {
            string name = Str(a, "preset") ?? throw new ArgumentException($"'preset' must be one of: {string.Join(", ", FxPresetNames)}");
            fx = FxPreset(name) is { } preset ? ToNode(preset) : new JsonObject();
        }
        foreach (string key in a.Select(k => k.Key))
            if (key != "preset" && !FxKinds.Any(k => k.Key == key))
                warnings.Add($"unknown argument '{key}' was ignored (arguments: reverb, delay, chorus, compressor, limiter, preset)");
        foreach (var (key, type) in FxKinds)
        {
            if (!a.ContainsKey(key)) continue;
            var v = a[key];
            if (v is null) { fx.Remove(key); continue; }
            if (v is JsonValue bv && bv.TryGetValue(out bool on))
            {
                if (fx[key] is JsonObject existing) existing["enabled"] = on;
                else if (on) fx[key] = new JsonObject();
                continue;
            }
            if (v is not JsonObject patch) throw new ArgumentException($"'{key}' must be an object of settings, true / false (switch on / off) or null (remove)");
            CheckKeys(type, patch, key + ".", warnings);
            if (fx[key] is not JsonObject target) fx[key] = target = new JsonObject();
            MergePatch(target, patch);
        }
        var result = FromNode<SongFx>(fx, "fx");
        if (result.Reverb == null && result.Delay == null && result.Chorus == null && result.Compressor == null && result.Limiter == null) result = null;
        if (result != null && SongValidator.RepairFx(result))
            warnings.Add("out-of-range effect values were clamped to their ranges (see the tool description)");
        Song.Fx = result;
        _w.SongEdited();
        return EffectsView(warnings);
    }

    // ------------------------------------------------------------------ automation

    static object LaneView(AutomationLane l) => new
    {
        param = l.Param, curve = l.Curve, points = l.Points.Select(p => new { step = p.Step, value = p.Value }),
    };

    object GetAutomation(JsonObject a)
    {
        if (a["channel"] != null)
        {
            int ci = ChannelIndex(a);
            var ch = Song.Channels[ci];
            return new { channel = ch.Name, index = ci, lanes = (ch.Automation ?? new()).Select(LaneView) };
        }
        return new
        {
            song = (Song.Automation ?? new()).Select(LaneView),
            channels = Song.Channels.Select((c, i) => (c, i)).Where(x => x.c.Automation is { Count: > 0 })
                .Select(x => new { index = x.i, name = x.c.Name, lanes = x.c.Automation!.Select(LaneView) }),
            lengthSteps = Song.LengthSteps,
        };
    }

    object SetAutomation(JsonObject a)
    {
        bool songLevel = a["channel"] == null;
        int ci = songLevel ? -1 : ChannelIndex(a);
        string where = songLevel ? "song" : $"channel '{Song.Channels[ci].Name}'";
        var lanes = songLevel ? Song.Automation : Song.Channels[ci].Automation;
        void Store(List<AutomationLane>? l)
        {
            if (l is { Count: 0 }) l = null;
            if (songLevel) Song.Automation = l; else Song.Channels[ci].Automation = l;
        }
        string[] valid = songLevel ? AutomationLane.SongParams : AutomationLane.ChannelParams;
        string[] other = songLevel ? AutomationLane.ChannelParams : AutomationLane.SongParams;
        bool clear = Bool(a, "clear") == true;
        string? param = Str(a, "param")?.Trim();

        if (string.IsNullOrEmpty(param))
        {
            if (!clear) throw new ArgumentException($"'param' is required (one of: {string.Join(", ", valid)}); or clear:true without param to remove every lane of the {where}");
            int removed = lanes?.Count ?? 0;
            Store(null);
            _w.SongEdited();
            return new { target = where, removedLanes = removed };
        }
        string? canon = valid.FirstOrDefault(p => string.Equals(p, param, StringComparison.OrdinalIgnoreCase));
        if (canon == null)
        {
            string hint = other.Contains(param, StringComparer.OrdinalIgnoreCase)
                ? songLevel ? $" '{param}' is a channel param: give the channel." : $" '{param}' is a song param: omit 'channel'."
                : "";
            throw new ArgumentException($"Unknown {(songLevel ? "song" : "channel")} automation param '{param}'. Valid: {string.Join(", ", valid)}.{hint}");
        }

        var points = new List<AutomationPoint>();
        if (a["points"] is JsonArray arr)
        {
            foreach (var item in arr)
            {
                double? step, value;
                if (item is JsonObject o) { step = Num(o, "step"); value = Num(o, "value"); }
                else if (item is JsonArray pair && pair.Count == 2)
                {
                    var tmp = new JsonObject { ["step"] = pair[0]?.DeepClone(), ["value"] = pair[1]?.DeepClone() };
                    step = Num(tmp, "step"); value = Num(tmp, "value");
                }
                else throw new ArgumentException("each point must be {\"step\": number, \"value\": number} (or a [step, value] pair)");
                if (step == null || value == null) throw new ArgumentException("each point needs a numeric 'step' and 'value'");
                if (step < 0 || step > SongValidator.MaxSteps) throw new ArgumentException($"point step {step} is outside 0..{SongValidator.MaxSteps}");
                points.Add(new AutomationPoint { Step = step.Value, Value = value.Value });
            }
            if (points.Count > SongValidator.MaxAutomationPoints) throw new ArgumentException($"a lane can have at most {SongValidator.MaxAutomationPoints} points");
        }
        else if (a["points"] != null) throw new ArgumentException("'points' must be an array of {step, value}");
        else if (!clear) throw new ArgumentException("'points' is required: an array of {step, value} (an empty array or clear:true removes the lane)");

        var existing = lanes?.FirstOrDefault(l => string.Equals(l.Param, canon, StringComparison.OrdinalIgnoreCase));
        if (clear || points.Count == 0)
        {
            lanes?.RemoveAll(l => string.Equals(l.Param, canon, StringComparison.OrdinalIgnoreCase));
            Store(lanes);
            _w.SongEdited();
            return new { target = where, param = canon, removed = existing != null };
        }

        string curve = Str(a, "curve")?.Trim().ToLowerInvariant() ?? existing?.Curve ?? "linear";
        if (!AutomationLane.Curves.Contains(curve)) throw new ArgumentException($"Unknown curve '{curve}'. Valid: {string.Join(", ", AutomationLane.Curves)}");

        var warnings = new List<string>();
        var (lo, hi) = SongValidator.LaneRange(canon);
        if (points.Any(p => p.Value < lo || p.Value > hi))
        {
            warnings.Add($"values outside the range of '{canon}' ({lo}..{hi}) were clamped");
            foreach (var p in points) p.Value = Math.Clamp(p.Value, lo, hi);
        }
        points = points.OrderBy(p => p.Step).ToList();
        if (points[^1].Step > Song.LengthSteps) warnings.Add($"some points lie after the end of the song (lengthSteps {Song.LengthSteps})");

        var lane = new AutomationLane { Param = canon, Curve = curve, Points = points };
        lanes ??= new();
        int at = lanes.FindIndex(l => string.Equals(l.Param, canon, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) lanes[at] = lane; else lanes.Add(lane);
        lanes.RemoveAll(l => !ReferenceEquals(l, lane) && string.Equals(l.Param, canon, StringComparison.OrdinalIgnoreCase));
        Store(lanes);
        _w.SongEdited();

        // what will not be heard
        warnings.AddRange(EngineNotes(songLevel ? "song:" : $"channel {ci}:").Where(w => w.Contains($"'{canon}'")));
        var fx = Song.Fx;
        string? needs = canon switch
        {
            "reverbSend" or "fx.reverb.level" when fx?.Reverb is not { Enabled: true } => "reverb",
            "delaySend" or "fx.delay.level" or "fx.delay.feedback" when fx?.Delay is not { Enabled: true } => "delay",
            "chorusSend" or "fx.chorus.level" when fx?.Chorus is not { Enabled: true } => "chorus",
            _ => null,
        };
        if (needs != null) warnings.Add($"'{canon}' has no effect until the song {needs} exists: set_effects {{\"{needs}\":{{}}}}");
        if (!songLevel && canon is "cutoff" or "resonance" && Con.SupportsSynthFeatures)
        {
            var ch = Song.Channels[ci];
            var used = ch.Notes.Select(n => n.Instrument ?? ch.Instrument).Append(ch.Instrument).Distinct().Select(i => Song.FindInstrument(i)).Where(i => i != null).ToList();
            if (used.Count > 0 && used.All(i => i!.Filter == null))
                warnings.Add($"none of the instruments used on {where} has a filter, so '{canon}' automation has nothing to move: give the instrument a filter (upsert_instrument {{\"id\":{ch.Instrument},\"filter\":{{\"cutoffHz\":800}}}})");
        }
        return new { target = where, param = canon, curve, points = points.Count, firstStep = points[0].Step, lastStep = points[^1].Step, warnings };
    }

    // ------------------------------------------------------------------ mix analysis

    object AnalyzeMix(JsonObject a)
    {
        double tail = Math.Clamp(Num(a, "tailSeconds") ?? 1.5, 0, 60);
        // snapshot on the UI thread, render on this (request) thread
        var (song, con) = Ui(() => (ProjectIO.Clone(Song), Con));
        int from = Math.Clamp(Int(a, "fromStep") ?? 0, 0, Math.Max(0, song.LengthSteps - 1));
        int to = Int(a, "toStep") is { } t ? Math.Clamp(t, from + 1, song.LengthSteps) : -1;
        double seconds = ((to < 0 ? song.LengthSteps : to) - from) * song.StepSeconds + tail;
        if (seconds > MixAdvisor.MaxAnalyzeSeconds)
            throw new ArgumentException($"The range to analyse is {seconds / 60:0} minutes long; the limit is {MixAdvisor.MaxAnalyzeSeconds / 60:0} minutes (use fromStep / toStep)");
        var analysis = MixAdvisor.Analyze(song, con, tail, from, to);
        string line = MixAdvisor.StatusLine(analysis);
        _w.Dispatcher.BeginInvoke(() => _w.ShowStatus("MIX: " + line, analysis.LimiterOverdriven || analysis.ClippedSamples > 0));
        return MixAdvisor.Report(analysis).ToJsonString(Pretty);
    }

    // ------------------------------------------------------------------ DX7 SysEx

    const int MaxSysexBytes = 4 * 1024 * 1024, MaxInstruments = 2000;

    object ImportDx7(JsonObject a)
    {
        string path = StudioPaths.Resolve(Str(a, "path") ?? "", ".syx");
        if (!File.Exists(path)) throw new FileNotFoundException("SysEx file not found: " + path);
        long size = new FileInfo(path).Length;
        if (size > MaxSysexBytes) throw new ArgumentException($"'{Path.GetFileName(path)}' is {size / 1024} KB - too large for a DX7 voice file (a 32-voice bank is 4104 bytes)");
        var voices = DxSysex.Parse(File.ReadAllBytes(path), out var parserWarnings);
        var listing = voices.Select((v, i) => new { number = i + 1, name = v.name.Trim(), algorithm = v.patch.Algorithm }).ToList();
        if (voices.Count == 0)
            throw new InvalidDataException($"No DX7 voices found in '{Path.GetFileName(path)}': {string.Join("; ", parserWarnings)}");
        if (Bool(a, "listOnly") == true)
            return new { file = path, voicesInFile = listing, imported = Array.Empty<object>(), warnings = parserWarnings };

        // which voices: names (case-insensitive) or 1-based numbers
        var picked = new List<int>();
        if (a["voices"] is JsonArray want && want.Count > 0)
        {
            foreach (var w in want)
            {
                if (w is not JsonValue v) throw new ArgumentException("'voices' must be an array of voice names or numbers");
                int idx;
                if (v.TryGetValue(out int n) || (v.TryGetValue(out string? s) && int.TryParse(s, out n) && !voices.Any(x => string.Equals(x.name.Trim(), s!.Trim(), StringComparison.OrdinalIgnoreCase))))
                {
                    if (n < 1 || n > voices.Count) throw new ArgumentException($"Voice number {n} is out of range: the file has voices 1..{voices.Count}");
                    idx = n - 1;
                }
                else
                {
                    string name = (v.TryGetValue(out string? s2) ? s2 : null)?.Trim() ?? "";
                    idx = voices.FindIndex(x => string.Equals(x.name.Trim(), name, StringComparison.OrdinalIgnoreCase));
                    if (idx < 0) throw new ArgumentException($"No voice named '{name}' in the file. Voices: {string.Join(", ", listing.Select(l => $"{l.number} {l.name}"))}");
                }
                if (!picked.Contains(idx)) picked.Add(idx);
            }
        }
        else if (a["voices"] is null or JsonArray) picked.AddRange(Enumerable.Range(0, voices.Count));
        else throw new ArgumentException("'voices' must be an array of voice names or numbers");
        if (Song.Instruments.Count + picked.Count > MaxInstruments) throw new ArgumentException($"A song can hold at most {MaxInstruments} instruments");

        string prefix = Str(a, "prefix") ?? "";
        var warnings = new List<string>(parserWarnings);
        var imported = new List<object>();
        int nextId = Song.Instruments.Count == 0 ? 1 : Song.Instruments.Max(i => i.Id) + 1;
        foreach (int idx in picked)
        {
            var (rawName, patch) = voices[idx];
            string baseName = (prefix + rawName.Trim()).Trim();
            if (baseName.Length == 0) baseName = $"{prefix}DX Voice {idx + 1}".Trim();
            string name = baseName;
            for (int k = 2; Song.FindInstrument(name) != null; k++) name = $"{baseName} {k}";
            var ins = DxSysex.ToInstrument(name, patch);
            ins.Id = nextId++;
            SongValidator.RepairInstrument(ins);
            if (!DxVoice.HasAudibleCarrier(patch)) warnings.Add($"'{name}' is silent: no carrier operator has an output level above 0 (an empty / init voice)");
            Song.Instruments.Add(ins);
            imported.Add(new { id = ins.Id, name, voiceNumber = idx + 1, algorithm = patch.Algorithm, algorithmRouting = DxVoice.DescribeAlgorithm(patch.Algorithm) });
        }
        if (!Con.SupportsSynthFeatures)
            warnings.Add($"console '{Con.Id}' ignores DX instruments: they only sound on the 'studio' console");
        _w.SongEdited();
        return new { file = path, voicesInFile = voices.Count, imported, warnings };
    }

    object ExportDx7(JsonObject a)
    {
        var chosen = new List<Instrument>();
        if (a["instruments"] is JsonArray want && want.Count > 0)
        {
            foreach (var w in want)
            {
                int id = InstrumentId(w) ?? throw new ArgumentException("'instruments' must be an array of instrument ids or names");
                var ins = Song.FindInstrument(id)!;
                if (ins.Dx == null) throw new ArgumentException($"Instrument {ins} has no dx patch - only DX instruments can be written as DX7 SysEx");
                if (!chosen.Contains(ins)) chosen.Add(ins);
            }
        }
        else chosen.AddRange(Song.Instruments.Where(i => i.Dx != null));
        if (chosen.Count == 0) throw new ArgumentException("This song has no DX instruments (instruments with a 'dx' block) to export");
        var warnings = new List<string>();
        if (chosen.Count > 32)
        {
            warnings.Add($"a DX7 bank holds 32 voices: the first 32 of {chosen.Count} DX instruments were written (pass 'instruments' to choose)");
            chosen = chosen.Take(32).ToList();
        }
        string path = StudioPaths.ResolveForWrite(Str(a, "path") ?? "", ".syx");
        // like the CLI: a leading "DX " is dropped so more of the name fits into the DX7's 10 characters
        static string VoiceName(Instrument i) => i.Name.StartsWith("DX ", StringComparison.Ordinal) ? i.Name[3..] : i.Name;
        var bytes = DxSysex.EncodeBulk(chosen.Select(i => (VoiceName(i), i.Dx!)).ToList());
        File.WriteAllBytes(path, bytes);
        return new
        {
            exported = path, bytes = bytes.Length, format = "DX7 32-voice bulk dump",
            voices = chosen.Select((i, n) => new { number = n + 1, id = i.Id, name = i.Name, voiceName = VoiceName(i).Length > 10 ? VoiceName(i)[..10] : VoiceName(i) }),
            note = chosen.Count < 32 ? $"{32 - chosen.Count} unused slots were filled with silent INIT VOICE entries; DX7 voice names hold 10 characters (a leading 'DX ' is dropped)" : "DX7 voice names hold 10 characters (a leading 'DX ' is dropped)",
            warnings,
        };
    }

    // ------------------------------------------------------------------ registration

    void RegisterSynth()
    {
        Add("get_effects",
            "The song effects (song.fx) with every parameter, which channels send to them, the output limiter mode (\"tanh\" = classic soft clipper, \"lookahead\" = fx.limiter) and warnings " +
            "(sends without an effect, effects nobody sends to). fx is null for a song without effects (the classic signal path).",
            Schema(""),
            _ => EffectsView(new List<string>()));

        Add("set_effects",
            "Create, change or remove the song effects (works on every console; not authentic on the classic chips). MERGE-PATCH: only the supplied fields change; an effect given as {} is created with its defaults, " +
            "true / false switches it on / off keeping its settings, null removes it. " +
            "SEND EFFECTS - a channel only reaches them through its send level (set_channel reverbSend / delaySend / chorusSend 0..1): " +
            "reverb {enabled, size 0..1 (0.6), decaySeconds 0.1..20 (2.2), damping 0..1 (0.5), preDelayMs 0..250 (15), lowCutHz (150; keeps bass out of the tail), level 0..2 (0.5)}; " +
            "delay {enabled, timeSteps (3 = dotted eighth at 4 steps per beat; fractions allowed), timeMs 1..4000 (0 = use timeSteps), feedback 0..0.95 (0.4), pingPong (true), lowCutHz (200), highCutHz (6000), level 0..2 (0.6)}; " +
            "chorus {enabled, rateHz 0.01..10 (0.6), depthMs 0..10 (3), voices 1..4 (2), level 0..2 (0.7)}. " +
            "MASTER: compressor {enabled, thresholdDb -60..0 (-14), ratio 1..20 (3), attackMs (15), releaseMs (180), makeupDb -12..24 (0)}; " +
            "limiter {enabled, ceilingDb -12..0 (-0.3), releaseMs 10..2000 (120)} - a look-ahead brick-wall limiter that REPLACES the output soft clipper: enable it whenever analyze_mix reports limiterOverdriven or clipping. " +
            "preset replaces all current effects first (then the other arguments are merged on top): none, master (compressor + limiter), room, hall, echo (delay + small reverb), space (long reverb + delay + chorus), club (reverb + delay + compressor); " +
            "every preset except none includes the limiter. Presets only create the effects - set the channel sends yourself. " +
            "Examples: {\"preset\":\"hall\"} · {\"reverb\":{\"decaySeconds\":4,\"level\":0.6},\"limiter\":{}} · {\"delay\":null} · {\"chorus\":false}. Returns the same as get_effects.",
            Schema("\"reverb\":{\"type\":[\"object\",\"boolean\",\"null\"],\"description\":\"Settings to merge, true/false = on/off, null = remove\"}," +
                   "\"delay\":{\"type\":[\"object\",\"boolean\",\"null\"],\"description\":\"Settings to merge, true/false = on/off, null = remove\"}," +
                   "\"chorus\":{\"type\":[\"object\",\"boolean\",\"null\"],\"description\":\"Settings to merge, true/false = on/off, null = remove\"}," +
                   "\"compressor\":{\"type\":[\"object\",\"boolean\",\"null\"],\"description\":\"Settings to merge, true/false = on/off, null = remove\"}," +
                   "\"limiter\":{\"type\":[\"object\",\"boolean\",\"null\"],\"description\":\"Settings to merge, true/false = on/off, null = remove\"}," +
                   "\"preset\":{\"type\":\"string\",\"enum\":[\"none\",\"master\",\"room\",\"hall\",\"echo\",\"space\",\"club\"],\"description\":\"Replace all effects with a named starting point\"}"),
            SetEffects);

        Add("get_automation",
            "Read automation lanes: with 'channel' that channel's lanes, without it the song-level lanes plus every channel that has lanes. Each lane is {param, curve, points:[{step, value}]}.",
            Schema(ChannelProp),
            GetAutomation);

        Add("set_automation",
            "Write one automation lane: a parameter that changes over time. Give 'channel' for a channel lane, omit it for a song-level lane. The lane for that param is REPLACED by the given points " +
            "(one lane per param); points:[] or clear:true removes it; clear:true without param removes every lane of the channel / song. " +
            "Between points the value is interpolated by 'curve': linear (default), step (hold until the next point) or smooth (ease in/out); before the first point the first value holds, after the last the last. " +
            "Steps are song steps from 0 (fractions allowed). " +
            "CHANNEL params: volume (absolute 0..2, replaces the channel volume), pan (-1..1), reverbSend / delaySend / chorusSend (absolute 0..1) - these work on every console; " +
            "cutoff (semitones ADDED to the instrument's filter cutoff, -96..96; the instrument needs a filter), resonance (absolute 0..1), pitchBend (semitones -48..48) - studio console only. " +
            "SONG params: master.volume (0..2, before compressor / limiter; use it for fade-ins / fade-outs), fx.reverb.level, fx.delay.level, fx.chorus.level (0..2), fx.delay.feedback (0..0.95). " +
            "Examples: filter sweep over 4 bars {\"channel\":\"Pad\",\"param\":\"cutoff\",\"curve\":\"smooth\",\"points\":[{\"step\":0,\"value\":-36},{\"step\":64,\"value\":12}]} · " +
            "fade-out {\"param\":\"master.volume\",\"points\":[{\"step\":224,\"value\":1},{\"step\":256,\"value\":0}]}. Values outside the range are clamped (reported in warnings).",
            Schema(ChannelProp.Replace("Channel index (0-based) or channel name", "Channel index (0-based) or name; omit for a song-level lane") +
                   ",\"param\":{\"type\":\"string\",\"description\":\"Channel: volume, pan, cutoff, resonance, pitchBend, reverbSend, delaySend, chorusSend. Song: master.volume, fx.reverb.level, fx.delay.level, fx.delay.feedback, fx.chorus.level\"}," +
                   "\"points\":{\"type\":\"array\",\"description\":\"The whole lane; an empty array removes it\",\"items\":{\"type\":\"object\",\"properties\":{\"step\":{\"type\":\"number\"},\"value\":{\"type\":\"number\"}},\"required\":[\"step\",\"value\"]}}," +
                   "\"curve\":{\"type\":\"string\",\"enum\":[\"linear\",\"step\",\"smooth\"],\"description\":\"Default linear (or the lane's current curve)\"}," +
                   "\"clear\":{\"type\":\"boolean\",\"description\":\"Remove the lane (or, without param, all lanes of the channel / song)\"}"),
            SetAutomation);

        AddBackground("analyze_mix",
            "Render the current song and measure it, so the mix can be judged without hearing it. Returns {summary, hints, analysis}. " +
            "summary: peakDb (null = the render is silent), lufs (integrated loudness, BS.1770; masters usually sit at -14..-9), crestDb (peak-to-RMS: about 3 = crushed, 10..16 = dynamic), clippedSamples, limiterMode (\"tanh\" soft clipper or \"lookahead\" limiter), " +
            "limiterDrive (peak going into the limiter, 1.0 = full scale), limiterOverdriven (true = the soft clipper audibly squashes the mix), limiterGainReductionDb, compressorGainReductionDb, warnings (features the engine ignored or clamped). " +
            "hints: plain-language advice, e.g. \"Master is too hot ... lower the track volumes by about 5 dB or enable the limiter\", \"The low end dominates\", \"Track 'Arp' is 24 dB below the loudest track\". " +
            "analysis: the full measurement - spectrum (8 bands sub / bass / lowMid / mid / highMid / presence / brilliance / air with db and percent of the energy), " +
            "channels (per track: notes, muted, peakDb, rmsDb of its contribution to the mix; a track without peakDb / rmsDb is silent), stereoWidth (0 = mono, 0.3..0.7 = wide, above 1 = phase problems), dcOffset, durationSeconds. " +
            "Typical loop: analyze_mix -> fix what the hints say (set_channel volume / eq, set_effects limiter / compressor) -> analyze_mix again.",
            Schema("\"tailSeconds\":{\"type\":\"number\",\"description\":\"Ring-out time rendered after the last step, 0..60 (default 1.5)\"}," +
                   "\"fromStep\":{\"type\":\"integer\",\"description\":\"Analyse only from this step (default 0)\"}," +
                   "\"toStep\":{\"type\":\"integer\",\"description\":\"Exclusive end step (default: the song end)\"}"),
            AnalyzeMix);

        Add("import_dx7_sysex",
            "Import Yamaha DX7 voices from a SysEx file (.syx) the user has on disk - a 32-voice bulk dump (4104 bytes) or a single-voice dump - as instruments of the current song (use them on the 'studio' console). " +
            "The patches are played by the studio's own 6-operator FM engine: an emulation in the style of the DX7, close in character but not sample-exact. " +
            "voices selects what to import: voice names (case-insensitive) or 1-based numbers in file order (1..32 for a bank); omit it to import every voice. listOnly:true only lists the voices in the file. " +
            "prefix is put in front of each instrument name (e.g. \"DX \"); a name that already exists gets a number appended. " +
            "A relative path is looked up in the workspace folder (Documents\\ChipTune Studio). Returns the new instrument ids / names (use them with set_channel instrument or per-note), the DX algorithm of each, and parser warnings " +
            "(checksum mismatch, truncated data ...). Example: {\"path\":\"C:\\\\Users\\\\me\\\\Downloads\\\\rom1a.syx\",\"voices\":[\"E.PIANO 1\",11],\"prefix\":\"DX \"}.",
            Schema("\"path\":{\"type\":\"string\",\"description\":\"Path of the .syx file (absolute, or relative to the workspace folder)\"}," +
                   "\"voices\":{\"type\":\"array\",\"items\":{\"type\":[\"string\",\"integer\"]},\"description\":\"Voice names or 1-based numbers to import (default: all)\"}," +
                   "\"prefix\":{\"type\":\"string\",\"description\":\"Text put in front of the instrument names (default none)\"}," +
                   "\"listOnly\":{\"type\":\"boolean\",\"description\":\"Only list the voices in the file, import nothing\"}", "path"),
            ImportDx7);

        Add("export_dx7_sysex",
            "Write DX instruments of the current song (instruments with a 'dx' block) as a Yamaha DX7 32-voice bulk dump (.syx, 4104 bytes) that DX7-compatible synths and editors can load. " +
            "Without 'instruments' the first 32 DX instruments are written; unused slots are filled with silent INIT VOICE entries. Only the dx patch is exported (not filter / unison / envelope fields). " +
            "A relative path is written to the workspace folder.",
            Schema("\"path\":{\"type\":\"string\",\"description\":\"Output path ending in .syx (absolute, or relative to the workspace folder)\"}," +
                   "\"instruments\":{\"type\":\"array\",\"items\":{\"type\":[\"integer\",\"string\"]},\"description\":\"Instrument ids or names to export, at most 32 (default: all DX instruments)\"}", "path"),
            ExportDx7);
    }
}
