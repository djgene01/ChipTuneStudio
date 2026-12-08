using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ChipTuneStudio.App.Mcp;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App;

// The instrument panel for people: search, a name box and gauges for the parameters one actually reaches for
// (wave, envelope, vibrato, filter, unison, the FM / DX levels, drum-machine and sample controls). Dragging a gauge
// edits the instrument in place (one undo step per drag); ♪ TEST plays the result. The JSON view stays for the rest.
public partial class MainWindow
{
    // ------------------------------------------------------------------ list: search, used filter, new, delete

    bool _usedOnly;

    HashSet<int> UsedInstrumentIds()
    {
        var used = new HashSet<int>();
        foreach (var ch in Song.Channels)
        {
            used.Add(ch.Instrument);
            foreach (var n in ch.Notes) if (n.Instrument is int id) used.Add(id);
        }
        return used;
    }

    HashSet<int>? _usedCache;

    /// <summary>Does the instrument pass the search box and the USED filter?</summary>
    bool InstrumentShown(Instrument i)
    {
        if (_usedOnly && !(_usedCache ??= UsedInstrumentIds()).Contains(i.Id)) return false;
        string q = InstrumentSearch?.Text.Trim() ?? "";
        if (q.Length == 0) return true;
        string hay = i.Name + " " + StudioTools.Family(i) + " " + i.For + " " + i.Id.ToString(CultureInfo.InvariantCulture);
        return q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => hay.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    void InstrumentSearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (InstrumentSearchHint == null) return;
        InstrumentSearchHint.Visibility = InstrumentSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_updating || Song == null) return;
        RebuildInstruments();
    }

    void InstrumentSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { InstrumentSearch.Text = ""; e.Handled = true; }
        else if (e.Key is Key.Down or Key.Enter && InstrumentList.Items.Count > 0)
        {
            InstrumentList.Focus();
            if (InstrumentList.ItemContainerGenerator.ContainerFromItem(InstrumentList.SelectedItem) is ListBoxItem item) item.Focus();
            e.Handled = true;
        }
    }

    void InstrumentUsed_Click(object sender, RoutedEventArgs e)
    {
        _usedOnly = !_usedOnly;
        UsedButton.Foreground = _usedOnly ? Gold : Brushes.White;
        UsedButton.Opacity = _usedOnly ? 1 : 0.7;
        RebuildInstruments();
    }

    void InstrumentList_DoubleClick(object sender, MouseButtonEventArgs e) => InstrumentAudition_Click(sender, e);

    void InstrumentJsonToggle_Click(object sender, RoutedEventArgs e)
    {
        bool show = JsonPanel.Visibility != Visibility.Visible;
        JsonPanel.Visibility = ApplyButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        JsonButton.Foreground = show ? Gold : Brushes.White;
    }

    string UniqueInstrumentName(string wanted)
    {
        string name = wanted;
        for (int n = 2; Song.Instruments.Any(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)); n++) name = $"{wanted} {n}";
        return name;
    }

    void InstrumentNew_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        var spec = _selectedChannel < Console.ChannelCount(Song) ? Console.SpecOf(Song, _selectedChannel) : null;
        var fresh = Console.CreateSong().Instruments;
        var template = fresh.FirstOrDefault(i => spec != null && i.Name == spec.DefaultInstrument) ?? fresh.FirstOrDefault(i => spec == null || Midi.KindOk(i.For, spec.Kind)) ?? fresh.First();
        var copy = System.Text.Json.JsonSerializer.Deserialize<Instrument>(System.Text.Json.JsonSerializer.Serialize(template, ProjectIO.Options), ProjectIO.Options)!;
        copy.Id = Song.Instruments.Count == 0 ? 1 : Song.Instruments.Max(i => i.Id) + 1;
        copy.Name = UniqueInstrumentName("My " + template.Name);
        Song.Instruments.Add(copy);
        _family = "ALL";
        if (InstrumentSearch.Text.Length > 0) { bool was = _updating; _updating = true; InstrumentSearch.Text = ""; _updating = was; }
        _selectedInstrumentId = copy.Id;
        SongEdited("new instrument " + copy.Name);
        ShowStatus($"NEW INSTRUMENT: {copy.Name.ToUpperInvariant()} · CHANGE IT BELOW, EQUIP PUTS IT ON THE CHANNEL");
    });

    void InstrumentDelete_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        if (SelectedInstrument is not { } ins) return;
        if (Song.Instruments.Count <= 1) { ShowStatus("A SONG NEEDS AT LEAST ONE INSTRUMENT", true); return; }
        var channels = Song.Channels.Select((c, i) => (c, i)).Where(x => x.c.Instrument == ins.Id).ToList();
        int notes = Song.Channels.Sum(c => c.Notes.Count(n => n.Instrument == ins.Id));
        Instrument Replacement(int channel)
        {
            var spec = channel < Console.ChannelCount(Song) ? Console.SpecOf(Song, channel) : null;
            return Song.Instruments.FirstOrDefault(i => i.Id != ins.Id && spec != null && i.Name == spec.DefaultInstrument)
                   ?? Song.Instruments.FirstOrDefault(i => i.Id != ins.Id && (spec == null || Midi.KindOk(i.For, spec.Kind)))
                   ?? Song.Instruments.First(i => i.Id != ins.Id);
        }
        if (channels.Count > 0 || notes > 0)
        {
            string use = (channels.Count > 0 ? $"the instrument of {string.Join(", ", channels.Select(x => x.c.Name))}" : "") +
                         (channels.Count > 0 && notes > 0 ? " and " : "") + (notes > 0 ? $"used by {notes} single note{(notes == 1 ? "" : "s")}" : "");
            string to = channels.Count > 0 ? $"\n\nThose channels switch to '{Replacement(channels[0].i).Name}'" + (channels.Count > 1 ? " (or their standard sound)" : "") + "; the notes go back to their channel's instrument." : "\n\nThose notes go back to their channel's instrument.";
            if (MessageBox.Show(this, $"'{ins.Name}' is {use}.{to}\n\nDelete it? (Ctrl+Z brings it back.)", "ChipTune Studio", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        }
        foreach (var (c, i) in channels) c.Instrument = Replacement(i).Id;
        foreach (var c in Song.Channels)
            foreach (var n in c.Notes)
                if (n.Instrument == ins.Id) n.Instrument = null;
        foreach (var list in _extraRows.Values) list.RemoveAll(r => r.InstrumentId == ins.Id);
        int at = Song.Instruments.IndexOf(ins);
        Song.Instruments.Remove(ins);
        _selectedInstrumentId = Song.Instruments[Math.Clamp(at, 0, Song.Instruments.Count - 1)].Id;
        SongEdited("delete instrument " + ins.Name);
        ShowStatus("DELETED " + ins.Name.ToUpperInvariant());
    });

    /// <summary>The instrument a piano key of the roll plays: the one picked in the list if this channel can play it, else the channel's.</summary>
    int AuditionInstrument()
    {
        var ch = Song.Channels[_selectedChannel];
        if (SelectedInstrument is { } pick && _selectedChannel < Console.ChannelCount(Song) && Midi.KindOk(pick.For, Console.SpecOf(Song, _selectedChannel).Kind)) return pick.Id;
        return ch.Instrument;
    }

    // ------------------------------------------------------------------ the friendly panel

    void ShowMachinePanel()
    {
        MachinePanel.Children.Clear();
        var ins = SelectedInstrument;
        if (ins == null) return;
        bool studio = Console.SupportsSynthFeatures;
        bool machine = studio && ins.Dx == null && ins.Drum != null;
        bool analog = studio && ins.Dx == null && ins.Drum == null && ins.Analog != null;
        bool dx = studio && ins.Dx != null;
        bool sample = ins.Sample != null && !dx && !machine && !analog;
        bool fm = ins.Fm is { Operators.Count: > 0 } && !dx && !machine && !analog && !sample;

        // ---- name
        var nameBox = new TextBox { Text = ins.Name, MaxLength = 40, Margin = new Thickness(0, 0, 0, 2), ToolTip = "The instrument's name - type a new one and press Enter" };
        void Rename()
        {
            string text = nameBox.Text.Trim();
            if (text.Length == 0 || text == ins.Name) { nameBox.Text = ins.Name; return; }
            string old = ins.Name;
            ins.Name = text;
            SongEdited($"rename instrument {old} to {text}");
            ShowStatus($"RENAMED TO {text.ToUpperInvariant()}");
        }
        nameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Rename(); e.Handled = true; } else if (e.Key == Key.Escape) { nameBox.Text = ins.Name; e.Handled = true; } };
        nameBox.LostKeyboardFocus += (_, _) => { if (ReferenceEquals(SelectedInstrument, ins)) Rename(); };
        MachinePanel.Children.Add(nameBox);
        string kind = dx ? "DX7-STYLE FM" : machine ? "DRUM MACHINE" : analog || StudioTools.Family(ins) == "analog" ? "ANALOG SYNTH" : sample ? "SAMPLE" : fm ? "FM" : ins.WaveData is { Length: > 1 } ? "WAVETABLE" : ins.DefaultNote != null ? "DRUM" : "CHIP VOICE";
        var used = UsedInstrumentIds().Contains(ins.Id);
        MachinePanel.Children.Add(new TextBlock { Text = $"#{ins.Id} · {kind} · {(used ? "used in this song" : "not used yet")}", ToolTip = $"Instrument {ins.Id}, made for {(string.IsNullOrEmpty(ins.For) ? "any" : "'" + ins.For + "'")} channels", Foreground = Soft, FontSize = 11, Margin = new Thickness(1, 0, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis });

        // ---- machine-specific controls
        if (machine && ins.Drum is { } d)
        {
            MachineHeader($"DRUM · {(d.Style ?? "808").ToUpperInvariant()} {(d.Type ?? "kick").ToUpperInvariant()}");
            MachineGauge("TUNE", -24, 24, d.Tune, "0", v => d.Tune = v, "Tuning in semitones", 1);
            MachineGauge("DECAY", 0, 1, d.Decay, "0.00", v => d.Decay = v, "Short .. long");
            MachineGauge("TONE", 0, 1, d.Tone, "0.00", v => d.Tone = v, "Dark .. bright");
            MachineGauge("SNAP", 0, 1, d.Snap, "0.00", v => d.Snap = v, "Kick / tom: attack punch. Snare: noise amount. Clap: tightness. Cymbals: noise mixed into the metal");
            MachineGauge("DRIVE", 0, 1, d.Drive, "0.00", v => d.Drive = v, "Saturation");
        }
        if (analog && ins.Analog is { } a)
        {
            int n = Math.Min(3, a.Oscillators?.Count ?? 0);
            MachineHeader($"ANALOG · {n} OSC{(a.Sync ? " · SYNC" : "")}");
            for (int i = 0; i < n; i++)
            {
                var osc = a.Oscillators![i];
                if (osc == null) continue;
                MachineGauge($"OSC {i + 1}", 0, 1, osc.Level, "0.00", v => osc.Level = v, $"Level of oscillator {i + 1} ({osc.Wave}, {osc.Octave:+0;-0;0} oct, {osc.Semitones:+0;-0;0} st, {osc.Cents:+0;-0;0} cents)");
            }
            MachineGauge("DRIFT", 0, 1, a.Drift, "0.00", v => a.Drift = v, "Random detune per note and oscillator");
            MachineGauge("NOISE", 0, 1, a.NoiseLevel, "0.00", v => a.NoiseLevel = v, "White noise level");
            MachineGauge("RING", 0, 1, a.RingLevel, "0.00", v => a.RingLevel = v, "Ring modulation of oscillator 1 x oscillator 2");
            MachineGauge("P.ENV", -48, 48, a.PitchEnvAmount, "0", v => a.PitchEnvAmount = v, $"Pitch envelope depth in semitones (target: {a.PitchEnvTarget}, decay {a.PitchEnvDecayMs} ms)", 1);
        }
        if (sample && ins.Sample is { } s)
        {
            MachineHeader(string.Create(CultureInfo.InvariantCulture, $"SAMPLE · {s.Seconds:0.00} S{(s.LoopStart >= 0 ? " · LOOP" : "")}"));
            MachinePanel.Children[^1].SetValue(ToolTipProperty, $"{s.Name}: {s.Frames} frames at {s.Rate} Hz");
            MachineGauge("ROOT", 0, 127, s.RootNote, "0", v => s.RootNote = (int)v, "Note at which the recording plays at its own pitch (60 = C4)", 1);
            MachineGauge("FINE", -100, 100, s.FineTuneCents, "0", v => s.FineTuneCents = v, "Fine tuning in cents", 1);
        }
        if (dx && ins.Dx is { } patch)
        {
            MachineHeader("DX · 6 OPERATORS");
            MachineGauge("ALGO", 1, 32, patch.Algorithm, "0", v => patch.Algorithm = (int)v, "Algorithm 1..32: how the six operators are wired (which ones are heard, which ones modulate)", 1);
            MachineGauge("FEEDBACK", 0, 7, patch.Feedback, "0", v => patch.Feedback = (int)v, "Feedback 0..7 (harsher, noisier)", 1);
            for (int i = 0; i < Math.Min(6, patch.Operators?.Count ?? 0); i++)
            {
                var op = patch.Operators![i];
                if (op == null) continue;
                MachineGauge($"OP {i + 1}", 0, 99, op.OutputLevel, "0", v => op.OutputLevel = (int)v, $"Output level of operator {i + 1}: loudness if it is a carrier of this algorithm, brightness if it modulates another operator", 1);
            }
        }
        if (fm && ins.Fm is { } f)
        {
            MachineHeader($"FM · {f.Operators.Count} OPERATORS");
            MachineGauge("ALGO", 0, 7, f.Algorithm, "0", v => f.Algorithm = (int)v, "Algorithm: how the operators are wired (2-operator chips: 0 = FM, 1 = both heard)", 1);
            MachineGauge("FEEDBACK", 0, 7, f.Feedback, "0", v => f.Feedback = (int)v, "Feedback of operator 1 (0..7): harsher, noisier", 1);
            for (int i = 0; i < Math.Min(4, f.Operators.Count); i++)
            {
                var op = f.Operators[i];
                if (op == null) continue;
                MachineGauge($"OP {i + 1}", 0, 127, 127 - op.Level, "0", v => op.Level = 127 - (int)v, $"Level of operator {i + 1} (127 = loudest): loudness of a heard operator, brightness of a modulating one", 1);
            }
        }

        // ---- wave
        bool plainWave = !dx && !machine && !analog && !sample && !fm && ins.WaveData is not { Length: > 1 };
        if (plainWave)
        {
            var waves = Song.Instruments.Where(i => i.For == ins.For && i.Wave != null && i.Fm == null && i.Dx == null && i.Drum == null && i.Analog == null && i.Sample == null)
                .Select(i => i.Wave!).Append(ins.Wave ?? "").Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(w => w).ToList();
            if (waves.Count > 1)
            {
                MachineHeader("SOUND");
                MachineCombo("WAVE", waves, ins.Wave ?? "", w => ins.Wave = w, "Waveform or built-in sound of this instrument (the choices are the ones this chip's instruments use)");
            }
        }

        // ---- envelope (the FM chips and the drum machines have their own)
        if (!dx && !machine && !fm)
        {
            MachineHeader("ENVELOPE");
            var curve = new Polyline { Stroke = Gold, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Bevel };
            var canvas = new Border { Height = 40, Margin = new Thickness(0, 0, 0, 3), Background = new SolidColorBrush(Color.FromRgb(0x06, 0x06, 0x20)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x40, 0x4C, 0xA8)), BorderThickness = new Thickness(1), Child = new Canvas { ClipToBounds = true, Children = { curve } }, ToolTip = "How the loudness of a note develops: attack - decay - sustain level - release" };
            void Draw()
            {
                double w = Math.Max(60, canvas.ActualWidth - 4), h = 34, hold = 400;
                double total = Math.Max(1, ins.AttackMs + ins.DecayMs + hold + ins.ReleaseMs), x = 2;
                double sus = Math.Clamp(ins.Sustain, 0, 1);
                var pts = new PointCollection { new(x, h + 2) };
                x += ins.AttackMs / total * w; pts.Add(new Point(x, 3));
                x += ins.DecayMs / total * w; pts.Add(new Point(x, 3 + (1 - (ins.DecayMs > 0 ? sus : 1)) * h));
                x += hold / total * w; pts.Add(new Point(x, 3 + (1 - (ins.DecayMs > 0 ? sus : 1)) * h));
                x += ins.ReleaseMs / total * w; pts.Add(new Point(x, h + 2));
                curve.Points = pts;
            }
            canvas.SizeChanged += (_, _) => Draw();
            MachinePanel.Children.Add(canvas);
            MachineGauge("ATTACK", 0, 2000, ins.AttackMs, "0", v => ins.AttackMs = (int)v, "Attack: milliseconds until the note is at full level (0 = at once)", 5, Draw, " ms");
            MachineGauge("DECAY", 0, 3000, ins.DecayMs, "0", v => ins.DecayMs = (int)v, "Decay: milliseconds to fall from full level to the sustain level (0 = no decay)", 10, Draw, " ms");
            MachineGauge("SUSTAIN", 0, 1, ins.Sustain, "0.00", v => ins.Sustain = v, "Sustain: the level a held note settles on (0 = the note dies away, 1 = stays at full level)", 0, Draw);
            MachineGauge("RELEASE", 0, 3000, ins.ReleaseMs, "0", v => ins.ReleaseMs = (int)v, "Release: milliseconds the note rings on after it ends", 10, Draw, " ms");
        }

        // ---- vibrato
        if (!machine)
        {
            MachineHeader("VIBRATO");
            MachineGauge("DEPTH", 0, 2, ins.VibratoDepth, "0.00", v => ins.VibratoDepth = v, "Vibrato depth in semitones (0 = none)");
            MachineGauge("RATE", 0, 12, ins.VibratoRate, "0.0", v => ins.VibratoRate = v, "Vibrato speed in Hz");
            MachineGauge("DELAY", 0, 1500, ins.VibratoDelayMs, "0", v => ins.VibratoDelayMs = (int)v, "Milliseconds before the vibrato starts", 10, null, " ms");
        }

        // ---- studio-console synth features
        if (studio)
        {
            MachineHeader("FILTER");
            MachineCheck(ins.Filter != null ? "ON" : "OFF - switch the filter on", ins.Filter != null, on => ins.Filter = on ? new FilterSettings { CutoffHz = 2400, Resonance = 0.2 } : null,
                "A resonant filter per note: the classic synth sound shaper (studio console only)");
            if (ins.Filter is { } flt)
            {
                MachineCombo("TYPE", SynthFeatures.FilterTypes, flt.Type ?? "lowpass", t => flt.Type = t, "lowpass = darker (24 = steeper), highpass = thinner, bandpass = nasal, notch = hollow");
                MachineGauge("CUTOFF", 4, 14.27, Math.Log2(Math.Clamp(flt.CutoffHz, 16, 19800)), "0", v => flt.CutoffHz = Math.Round(Math.Pow(2, v)), "Cutoff frequency in Hz", 0, null, " Hz", v => Math.Round(Math.Pow(2, v)));
                MachineGauge("RESO", 0, 1, flt.Resonance, "0.00", v => flt.Resonance = v, "Resonance: emphasis at the cutoff (the squelch)");
                MachineGauge("ENV", -96, 96, flt.EnvAmount, "0", v => flt.EnvAmount = v, "How many semitones the filter envelope opens (+) or closes (-) the filter at the start of each note", 1);
                MachineGauge("ENV DEC", 0, 3000, flt.DecayMs, "0", v => flt.DecayMs = (int)v, "Decay of the filter envelope in milliseconds", 10, null, " ms");
                MachineGauge("DRIVE", 0, 1, flt.Drive, "0.00", v => flt.Drive = v, "Saturation in front of the filter");
            }
            if (!dx && !machine && !fm && !sample && ins.WaveData is not { Length: > 1 })
            {
                MachineHeader("UNISON · SUB · GLIDE");
                MachineGauge("VOICES", 1, 7, ins.Unison?.Voices ?? 1, "0", v =>
                {
                    int n = (int)v;
                    if (n <= 1) ins.Unison = null; else (ins.Unison ??= new UnisonSettings()).Voices = n;
                }, "Unison: stacked, detuned copies of the oscillator (1 = off)", 1);
                MachineGauge("DETUNE", 0, 100, ins.Unison?.DetuneCents ?? 12, "0", v => { if (ins.Unison != null) ins.Unison.DetuneCents = v; }, "Detune of the unison copies in cents (needs VOICES above 1)", 1);
                MachineGauge("SPREAD", 0, 1, ins.Unison?.Spread ?? 0.5, "0.00", v => { if (ins.Unison != null) ins.Unison.Spread = v; }, "Stereo spread of the unison copies (needs VOICES above 1)");
                if (!analog) MachineGauge("SUB", 0, 1, ins.SubLevel, "0.00", v => ins.SubLevel = v, "Level of a square sub-oscillator one octave below");
                MachineGauge("GLIDE", 0, 500, ins.GlideMs, "0", v => ins.GlideMs = (int)v, "Portamento: milliseconds each note takes to slide in from the previous note of the track", 5, null, " ms");
            }
        }
        MachinePanel.Visibility = Visibility.Visible;
    }

    void MachineHeader(string text) =>
        MachinePanel.Children.Add(new PixelText { Text = text, Foreground = Gold, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 9, 0, 4) });

    /// <param name="show">Converts the gauge value to the number that is displayed (a logarithmic gauge).</param>
    void MachineGauge(string label, double min, double max, double value, string format, Action<double> set, string tip, double snap = 0, Action? after = null, string unit = "", Func<double, double>? show = null)
    {
        var text = new PixelText { Text = label, Foreground = Sky, Width = 88, HorizontalAlignment = HorizontalAlignment.Left, ClipToBounds = true };
        var number = new TextBlock { Width = 50, TextAlignment = TextAlignment.Right, FontSize = 11, Foreground = Soft, VerticalAlignment = VerticalAlignment.Center };
        string Show(double v) => (show?.Invoke(v) ?? v).ToString(format, CultureInfo.InvariantCulture) + unit;
        var gauge = new Slider { Minimum = min, Maximum = max, Value = double.IsFinite(value) ? Math.Clamp(value, min, max) : min, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
        if (snap > 0) { gauge.TickFrequency = snap; gauge.IsSnapToTickEnabled = true; }
        number.Text = Show(gauge.Value);
        gauge.ValueChanged += (_, _) =>
        {
            if (_updating) return;
            set(show == null ? Math.Round(gauge.Value, 2) : gauge.Value);
            number.Text = Show(gauge.Value);
            MarkEdited("change " + label.ToLowerInvariant() + " of " + (SelectedInstrument?.Name ?? "instrument"));
            ShowInstrumentJson();
            after?.Invoke();
        };
        var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
        DockPanel.SetDock(text, Dock.Left);
        DockPanel.SetDock(number, Dock.Right);
        row.Children.Add(text);
        row.Children.Add(number);
        row.Children.Add(gauge);
        MachinePanel.Children.Add(row);
    }

    void MachineCombo(string label, IEnumerable<string> items, string selected, Action<string> set, string tip)
    {
        var text = new PixelText { Text = label, Foreground = Sky, Width = 88, HorizontalAlignment = HorizontalAlignment.Left, ClipToBounds = true };
        var list = items.ToList();
        var box = new ComboBox { ItemsSource = list, SelectedItem = list.FirstOrDefault(i => string.Equals(i, selected, StringComparison.OrdinalIgnoreCase)), ToolTip = tip };
        box.SelectionChanged += (_, _) =>
        {
            if (_updating || box.SelectedItem is not string value) return;
            set(value);
            MarkEdited("change " + label.ToLowerInvariant() + " of " + (SelectedInstrument?.Name ?? "instrument"));
            ShowInstrumentJson();
        };
        var row = new DockPanel { Margin = new Thickness(0, 1, 0, 2) };
        DockPanel.SetDock(text, Dock.Left);
        row.Children.Add(text);
        row.Children.Add(box);
        MachinePanel.Children.Add(row);
    }

    /// <summary>A switch that changes which controls exist (the panel is rebuilt afterwards).</summary>
    void MachineCheck(string label, bool on, Action<bool> set, string tip)
    {
        var box = new CheckBox { Content = label, IsChecked = on, ToolTip = tip, Margin = new Thickness(0, 0, 0, 3), HorizontalAlignment = HorizontalAlignment.Left };
        box.Click += (_, _) =>
        {
            set(box.IsChecked == true);
            MarkEdited("switch the filter of " + (SelectedInstrument?.Name ?? "instrument"));
            ShowInstrument();
        };
        MachinePanel.Children.Add(box);
    }
}
