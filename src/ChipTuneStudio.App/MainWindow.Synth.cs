using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ChipTuneStudio.App.Audio;
using ChipTuneStudio.App.Mcp;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;
using Microsoft.Win32;

namespace ChipTuneStudio.App;

// The synth-engine side of the window: FX panel, MIX (analysis) panel, send gauges and badges on the channel rows,
// the automation strip, the instrument family filter and DX7 SysEx import.
public partial class MainWindow
{
    static readonly string[] Families = { "ALL", "CHIP", "DX", "ANALOG", "DRUMS", "SAMPLE" };

    string _family = "ALL";
    int _selectedInstrumentId;
    /// <summary>"fx", "mix" or null: what the floating panel shows.</summary>
    string? _overlayKind;
    bool _mixRunning;

    Brush Gold => (Brush)FindResource("Gold");
    Brush Sky => (Brush)FindResource("Sky");
    static readonly Brush Soft = new SolidColorBrush(Color.FromRgb(0xD8, 0xE0, 0xFF));

    sealed record InstrumentItem(Instrument Ins, string Tag)
    {
        public override string ToString() => $"{Ins.Id}: {Ins.Name}   [{Tag}]";
    }

    void InitSynthUi()
    {
        TopBar.SizeChanged += (_, _) => LayoutOverlay();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Overlay.Visibility == Visibility.Visible) { CloseOverlay(); e.Handled = true; }
        };
        foreach (string f in Families)
        {
            string family = f;
            var b = new Button { Content = f, Margin = new Thickness(0), Padding = new Thickness(4, 4, 3, 3), Tag = f };
            b.Click += (_, _) => { _family = family; RebuildInstruments(); };
            FamilyBar.Children.Add(b);
        }
    }

    /// <summary>Flag the song as changed by hand without rebuilding the whole window (gauges, check boxes).</summary>
    void MarkEdited(string label = "adjust a gauge")
    {
        bool was = _dirty;
        _dirty = true;
        _handEdited = true;
        if (!was) UpdateTitle();
        Commit(label, "gauge:" + label); // a drag of one gauge is one undo step
    }

    /// <summary>Everything in this file that depends on the song (called at the end of RefreshAll).</summary>
    void RefreshSynthUi()
    {
        UpdateSynthDemoButton();
        UpdateFxButton();
        RefreshAutomationStrip();
        if (_overlayKind == "fx") OverlayBody.Child = BuildFxPanel();
    }

    // ------------------------------------------------------------------ console box / synth demo

    void ConsoleBox_Changed(object sender, SelectionChangedEventArgs e) => UpdateSynthDemoButton();

    void UpdateSynthDemoButton() =>
        SynthDemoButton.Visibility = ConsoleBox.SelectedItem is ConsoleTemplate { SupportsSynthFeatures: true } ? Visibility.Visible : Visibility.Collapsed;

    // ------------------------------------------------------------------ channel rows: send gauges and badges

    void AddSynthRows(StackPanel stack, Channel ch)
    {
        var fx = Song.Fx;
        if (fx?.Reverb != null || fx?.Delay != null || fx?.Chorus != null || ch.ReverbSend > 0 || ch.DelaySend > 0 || ch.ChorusSend > 0)
        {
            var sends = new UniformGrid { Columns = 3, Margin = new Thickness(0, 6, 0, 0) };
            sends.Children.Add(SendGauge("REV", "Reverb", ch.ReverbSend, fx?.Reverb is { Enabled: true }, v => ch.ReverbSend = v));
            sends.Children.Add(SendGauge("DLY", "Delay", ch.DelaySend, fx?.Delay is { Enabled: true }, v => ch.DelaySend = v));
            sends.Children.Add(SendGauge("CHO", "Chorus", ch.ChorusSend, fx?.Chorus is { Enabled: true }, v => ch.ChorusSend = v));
            stack.Children.Add(sends);
        }

        var badges = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        void Badge(string text, Brush brush, string tip) =>
            badges.Children.Add(new PixelText { Text = text, Foreground = brush, Margin = new Thickness(0, 0, 10, 0), ToolTip = tip });
        if (ch.Duck is { } d)
        {
            string src = d.Source >= 0 && d.Source < Song.Channels.Count ? Song.Channels[d.Source].Name : "?";
            Badge("DUCK", Gold, string.Create(CultureInfo.InvariantCulture, $"Sidechain ducking: dips by {d.Depth * 100:0} % whenever '{src}' plays (attack {d.AttackMs:0} ms, release {d.ReleaseMs:0} ms)"));
        }
        if (ch.Automation is { Count: > 0 } lanes)
            Badge("AUTO " + lanes.Count, Sky, "Automation lanes: " + string.Join(", ", lanes.Select(l => $"{l.Param} ({l.Points?.Count ?? 0} points)")) + "\nSelect the channel to see them under the piano roll.");
        if (ch.Eq is { } eq)
            Badge("EQ", Soft, string.Create(CultureInfo.InvariantCulture,
                $"Channel EQ: low cut {eq.LowCutHz:0} Hz, high cut {eq.HighCutHz:0} Hz, low shelf {eq.LowShelfDb:+0.#;-0.#;0} dB @ {eq.LowShelfHz:0} Hz, high shelf {eq.HighShelfDb:+0.#;-0.#;0} dB @ {eq.HighShelfHz:0} Hz (0 = off)"));
        if (badges.Children.Count > 0) stack.Children.Add(badges);
    }

    FrameworkElement SendGauge(string label, string name, double value, bool effectOn, Action<double> set)
    {
        var text = new PixelText { Text = label, Foreground = Sky, Margin = new Thickness(0, 0, 4, 0) };
        var gauge = new Slider { Minimum = 0, Maximum = 1, Value = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0, VerticalAlignment = VerticalAlignment.Center, Opacity = effectOn ? 1 : 0.45 };
        void Tip() => gauge.ToolTip = string.Create(CultureInfo.InvariantCulture, $"{name} send {gauge.Value:0.00}") + (effectOn ? "" : $" - the song has no active {name.ToLowerInvariant()} (switch it on in FX)");
        Tip();
        gauge.ValueChanged += (_, _) =>
        {
            if (_updating) return;
            set(Math.Round(gauge.Value, 2));
            Tip();
            MarkEdited();
        };
        var dock = new DockPanel { Margin = new Thickness(0, 0, 6, 0) };
        DockPanel.SetDock(text, Dock.Left);
        dock.Children.Add(text);
        dock.Children.Add(gauge);
        return dock;
    }

    // ------------------------------------------------------------------ automation strip

    void RefreshAutomationStrip()
    {
        AutoStrip.Song = Song;
        AutoStrip.SelectedChannel = _selectedChannel;
        AutoStrip.Offset = RollScroll.HorizontalOffset;
        AutoStrip.StepW = Roll.StepW;
        AutoStrip.Visibility = !DrumsVisible && AutomationStrip.LanesOf(Song, _selectedChannel).Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutoStrip.InvalidateVisual();
    }

    void RollScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        SyncRollView();
    }

    // ------------------------------------------------------------------ instrument list with family filter

    static readonly Regex NumberArray = new(@"\[\s*(-?\d+(?:\.\d+)?(?:\s*,\s*-?\d+(?:\.\d+)?)*)\s*\]", RegexOptions.Compiled);

    void RebuildInstruments()
    {
        bool synthSet = Song.Instruments.Any(i => StudioTools.Family(i) is "dx" or "analog" or "sample");
        if (!synthSet) _family = "ALL";
        FamilyBar.Visibility = synthSet ? Visibility.Visible : Visibility.Collapsed;
        foreach (Button b in FamilyBar.Children)
        {
            string f = (string)b.Tag;
            int n = f == "ALL" ? Song.Instruments.Count : Song.Instruments.Count(i => StudioTools.Family(i).ToUpperInvariant() == f);
            b.Foreground = f == _family ? Gold : Brushes.White;
            b.Opacity = f == _family ? 1 : 0.75;
            b.ToolTip = f == "ALL" ? $"Show all {n} instruments" : $"Show only the {n} {f} instruments";
        }

        int keep = _selectedInstrumentId != 0 && Song.FindInstrument(_selectedInstrumentId) != null ? _selectedInstrumentId : SelectedInstrument?.Id ?? 0;
        _usedCache = null;
        bool synth = Console.SupportsSynthFeatures;
        var items = Song.Instruments
            .Where(i => (_family == "ALL" || StudioTools.Family(i).ToUpperInvariant() == _family) && InstrumentShown(i))
            .Select(i => new InstrumentItem(i, synth ? StudioTools.Family(i) : i.For)).ToList();
        bool was = _updating;
        _updating = true;
        try
        {
            InstrumentList.ItemsSource = items;
            var select = items.FirstOrDefault(x => x.Ins.Id == keep) ?? items.FirstOrDefault();
            InstrumentList.SelectedItem = select;
            if (select != null)
            {
                _selectedInstrumentId = select.Ins.Id;
                InstrumentList.ScrollIntoView(select);
            }
        }
        finally { _updating = was; }
        ShowInstrument();
    }

    Instrument? SelectedInstrument => (InstrumentList.SelectedItem as InstrumentItem)?.Ins;

    void SelectInstrument(int id)
    {
        var ins = Song.FindInstrument(id);
        if (ins == null) return;
        if (_family != "ALL" && StudioTools.Family(ins).ToUpperInvariant() != _family) _family = "ALL";
        _selectedInstrumentId = id;
        RebuildInstruments();
    }

    /// <summary>The instrument as indented JSON, with number lists (DX rates / levels, arpeggios) kept on one line.</summary>
    void ShowInstrument()
    {
        ShowInstrumentJson();
        ShowMachinePanel();
    }

    void ShowInstrumentJson() =>
        InstrumentJson.Text = SelectedInstrument is { } i
            ? NumberArray.Replace(InstrumentEditorJson(i), m => "[" + Regex.Replace(m.Groups[1].Value, @"\s+", " ") + "]")
            : "";

    void ImportDx7File(string fileName)
    {
        Try(() =>
        {
            var info = new FileInfo(fileName);
            if (info.Length > 4 * 1024 * 1024) throw new InvalidDataException("This file is too large to be a DX7 voice file (a 32-voice bank is 4104 bytes).");
            var voices = DxSysex.Parse(File.ReadAllBytes(fileName), out var warnings);
            if (voices.Count == 0)
                throw new InvalidDataException("No DX7 voices were found in this file.\n\n" + string.Join("\n", warnings));
            string question = $"Import {voices.Count} DX7 voice{(voices.Count == 1 ? "" : "s")} from {info.Name} as instruments?\n\n" +
                              string.Join(", ", voices.Take(32).Select(v => v.name.Trim())) + (voices.Count > 32 ? ", ..." : "") +
                              (warnings.Count > 0 ? "\n\nNotes:\n- " + string.Join("\n- ", warnings.Take(6)) : "") +
                              (Console.SupportsSynthFeatures ? "" : $"\n\nNote: {Console.Name} ignores DX instruments - they only sound on the Chip Studio console.");
            if (MessageBox.Show(this, question, "ChipTune Studio", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

            int nextId = Song.Instruments.Count == 0 ? 1 : Song.Instruments.Max(i => i.Id) + 1, firstId = nextId;
            for (int n = 0; n < voices.Count; n++)
            {
                var (rawName, patch) = voices[n];
                string baseName = rawName.Trim().Length > 0 ? rawName.Trim() : $"DX Voice {n + 1}";
                string name = baseName;
                for (int k = 2; Song.FindInstrument(name) != null; k++) name = $"{baseName} {k}";
                var ins = DxSysex.ToInstrument(name, patch);
                ins.Id = nextId++;
                SongValidator.RepairInstrument(ins);
                Song.Instruments.Add(ins);
            }
            _family = "DX";
            _selectedInstrumentId = firstId;
            SongEdited();
            ShowStatus($"IMPORTED {voices.Count} DX7 VOICE{(voices.Count == 1 ? "" : "S")}");
        });
    }

    // ------------------------------------------------------------------ floating panel (FX / MIX)

    void LayoutOverlay()
    {
        if (Overlay == null || Overlay.Visibility != Visibility.Visible || Content is not FrameworkElement root) return;
        double top = TopBar.ActualHeight + 12;
        Overlay.Margin = new Thickness(0, top, 0, 0);
        Overlay.MaxHeight = Math.Max(150, root.ActualHeight - top - BottomBar.ActualHeight - 16);
        Overlay.MaxWidth = Math.Max(300, root.ActualWidth - 30);
    }

    void ShowOverlay(string kind, string title, UIElement body)
    {
        _overlayKind = kind;
        OverlayTitle.Text = title;
        OverlayBody.Child = body;
        Overlay.Visibility = Visibility.Visible;
        LayoutOverlay();
        UpdateFxButton();
    }

    public void CloseOverlay()
    {
        _overlayKind = null;
        Overlay.Visibility = Visibility.Collapsed;
        OverlayBody.Child = null;
        UpdateFxButton();
    }

    void OverlayClose_Click(object sender, RoutedEventArgs e) => CloseOverlay();

    void Fx_Click(object sender, RoutedEventArgs e)
    {
        if (_overlayKind == "fx") CloseOverlay(); else ShowFxPanel();
    }

    void Mix_Click(object sender, RoutedEventArgs e) => ShowMixPanel();

    /// <summary>FX lights up when the song has an active effect.</summary>
    void UpdateFxButton()
    {
        var fx = Song.Fx;
        bool active = fx != null && (fx.Reverb is { Enabled: true } || fx.Delay is { Enabled: true } || fx.Chorus is { Enabled: true } || fx.Compressor is { Enabled: true } || fx.Limiter is { Enabled: true });
        FxButton.Foreground = _overlayKind == "fx" || active ? Gold : Brushes.White;
        FxButton.Content = active ? "Effects ★" : "Effects";
    }

    // ------------------------------------------------------------------ FX panel

    public void ShowFxPanel() => ShowOverlay("fx", "♪ SONG EFFECTS", BuildFxPanel());

    /// <summary>An edit made in the FX panel: the song is dirty, the next PLAY renders it with the new settings.</summary>
    void FxEdited(bool structure)
    {
        MarkEdited();
        UpdateFxButton();
        if (!structure) return;
        // an effect appeared / was switched: the send gauges of the channel rows follow, and the panel is rebuilt
        bool was = _updating;
        _updating = true;
        try { RebuildChannels(); }
        finally { _updating = was; }
        if (_overlayKind == "fx") OverlayBody.Child = BuildFxPanel();
    }

    UIElement BuildFxPanel()
    {
        var fx = Song.Fx;
        SongFx Fx() => Song.Fx ??= new SongFx();

        var left = new StackPanel { Width = 262, Margin = new Thickness(0, 0, 14, 0) };
        var right = new StackPanel { Width = 262 };

        // ---- reverb
        var rv = fx?.Reverb;
        var rvd = rv ?? new ReverbSettings();
        left.Children.Add(FxHeader("REVERB", rv is { Enabled: true }, "Algorithmic stereo reverb, fed by the channels' REV sends",
            on => { var f = Fx(); f.Reverb ??= new ReverbSettings(); f.Reverb.Enabled = on; }));
        left.Children.Add(FxGauge("SIZE", 0, 1, rvd.Size, "0.00", rv != null, v => rv!.Size = v, "Room size 0..1"));
        left.Children.Add(FxGauge("DECAY", 0.1, Math.Max(10, rvd.DecaySeconds), rvd.DecaySeconds, "0.0 S", rv != null, v => rv!.DecaySeconds = v, "Decay time (RT60) in seconds"));
        left.Children.Add(FxGauge("DAMP", 0, 1, rvd.Damping, "0.00", rv != null, v => rv!.Damping = v, "High-frequency damping 0..1"));
        left.Children.Add(FxGauge("LEVEL", 0, 2, rvd.Level, "0.00", rv != null, v => rv!.Level = v, "Reverb return level 0..2"));

        // ---- delay
        var dl = fx?.Delay;
        var dld = dl ?? new DelaySettings();
        left.Children.Add(FxHeader("DELAY", dl is { Enabled: true }, "Stereo feedback delay, fed by the channels' DLY sends",
            on => { var f = Fx(); f.Delay ??= new DelaySettings(); f.Delay.Enabled = on; }));
        left.Children.Add(FxGauge("TIME", 0.5, Math.Max(16, dld.TimeSteps), dld.TimeSteps, "0.0 ST", dl != null, v => { dl!.TimeSteps = v; dl.TimeMs = 0; },
            "Delay time in steps (3 = dotted eighth at 4 steps per beat)" + (dld.TimeMs > 0 ? string.Create(CultureInfo.InvariantCulture, $" - this song uses a fixed {dld.TimeMs:0} ms; moving the gauge switches to steps") : ""), 0.5));
        left.Children.Add(FxGauge("FEEDBACK", 0, 0.95, dld.Feedback, "0.00", dl != null, v => dl!.Feedback = v, "Feedback 0..0.95 (how long the repeats go on)"));
        left.Children.Add(FxGauge("LEVEL", 0, 2, dld.Level, "0.00", dl != null, v => dl!.Level = v, "Delay return level 0..2"));
        var ping = new CheckBox { Content = "PING-PONG", IsChecked = dld.PingPong, IsEnabled = dl != null, Margin = new Thickness(0, 3, 0, 2), ToolTip = "Repeats alternate left / right" };
        void PingChanged(object s, RoutedEventArgs e) { if (_updating || dl == null) return; dl.PingPong = ping.IsChecked == true; FxEdited(false); }
        ping.Checked += PingChanged;
        ping.Unchecked += PingChanged;
        left.Children.Add(ping);

        // ---- chorus
        var ch = fx?.Chorus;
        var chd = ch ?? new ChorusSettings();
        right.Children.Add(FxHeader("CHORUS", ch is { Enabled: true }, "Stereo chorus, fed by the channels' CHO sends",
            on => { var f = Fx(); f.Chorus ??= new ChorusSettings(); f.Chorus.Enabled = on; }));
        right.Children.Add(FxGauge("RATE", 0.05, Math.Max(5, chd.RateHz), chd.RateHz, "0.00 HZ", ch != null, v => ch!.RateHz = v, "Modulation rate in Hz"));
        right.Children.Add(FxGauge("DEPTH", 0, 10, chd.DepthMs, "0.0 MS", ch != null, v => ch!.DepthMs = v, "Modulation depth in ms"));
        right.Children.Add(FxGauge("LEVEL", 0, 2, chd.Level, "0.00", ch != null, v => ch!.Level = v, "Chorus return level 0..2"));

        // ---- compressor
        var cp = fx?.Compressor;
        var cpd = cp ?? new CompressorSettings();
        right.Children.Add(FxHeader("COMPRESSOR", cp is { Enabled: true }, "Master bus compressor (glue)",
            on => { var f = Fx(); f.Compressor ??= new CompressorSettings(); f.Compressor.Enabled = on; }));
        right.Children.Add(FxGauge("THRESH", -60, 0, cpd.ThresholdDb, "0 DB", cp != null, v => cp!.ThresholdDb = v, "Threshold in dBFS: louder signal is reduced", 1));
        right.Children.Add(FxGauge("RATIO", 1, 20, cpd.Ratio, "0.0", cp != null, v => cp!.Ratio = v, "Compression ratio 1..20", 0.5));
        right.Children.Add(FxGauge("MAKEUP", -12, 24, cpd.MakeupDb, "0.0 DB", cp != null, v => cp!.MakeupDb = v, "Make-up gain in dB", 0.5));

        // ---- limiter
        var lm = fx?.Limiter;
        var lmd = lm ?? new LimiterSettings();
        right.Children.Add(FxHeader("LIMITER", lm is { Enabled: true }, "Look-ahead brick-wall limiter: replaces the output soft clipper, so a hot mix stays clean",
            on => { var f = Fx(); f.Limiter ??= new LimiterSettings(); f.Limiter.Enabled = on; }));
        right.Children.Add(FxGauge("CEILING", -12, 0, lmd.CeilingDb, "0.0 DB", lm != null, v => lm!.CeilingDb = v, "Output ceiling in dBFS", 0.1));

        var panel = new WrapPanel();
        panel.Children.Add(left);
        panel.Children.Add(right);
        var note = new TextBlock
        {
            Text = "Reverb, delay and chorus only sound on channels whose REV / DLY / CHO send is up (channel list). Changes apply at the next PLAY.",
            TextWrapping = TextWrapping.Wrap, Foreground = Soft, FontSize = 11, Margin = new Thickness(0, 8, 0, 0), MaxWidth = 538, HorizontalAlignment = HorizontalAlignment.Left,
        };
        var all = new StackPanel();
        all.Children.Add(panel);
        all.Children.Add(note);
        return all;
    }

    FrameworkElement FxHeader(string title, bool on, string tip, Action<bool> set)
    {
        var box = new CheckBox { Content = title, IsChecked = on, Foreground = Gold, Margin = new Thickness(0, 8, 0, 4), ToolTip = tip, HorizontalAlignment = HorizontalAlignment.Left };
        // Checked / Unchecked (not Click) so that keyboard, mouse and UI automation all go the same way
        void Changed(object s, RoutedEventArgs e) { if (_updating) return; set(box.IsChecked == true); FxEdited(true); }
        box.Checked += Changed;
        box.Unchecked += Changed;
        return box;
    }

    FrameworkElement FxGauge(string label, double min, double max, double value, string format, bool enabled, Action<double> set, string tip, double snap = 0)
    {
        var text = new PixelText { Text = label, Foreground = Sky, Width = 100, HorizontalAlignment = HorizontalAlignment.Left, ClipToBounds = true };
        var number = new TextBlock { Width = 56, TextAlignment = TextAlignment.Right, FontSize = 11, Foreground = Soft };
        string Show(double v) => v.ToString(format, CultureInfo.InvariantCulture).ToLowerInvariant();
        var gauge = new Slider { Minimum = min, Maximum = max, Value = double.IsFinite(value) ? Math.Clamp(value, min, max) : min, Width = 100, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
        if (snap > 0) { gauge.TickFrequency = snap; gauge.IsSnapToTickEnabled = true; }
        number.Text = Show(gauge.Value);
        gauge.ValueChanged += (_, _) =>
        {
            if (_updating || !enabled) return;
            set(Math.Round(gauge.Value, 3));
            number.Text = Show(gauge.Value);
            FxEdited(false);
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2), IsEnabled = enabled, Opacity = enabled ? 1 : 0.4 };
        row.Children.Add(text);
        row.Children.Add(gauge);
        row.Children.Add(number);
        return row;
    }

    // ------------------------------------------------------------------ MIX panel

    /// <summary>Render and measure the song off the UI thread, then show loudness, peak, clipping, spectrum and track levels.</summary>
    public void ShowMixPanel()
    {
        if (_mixRunning) return;
        if (Song.DurationSeconds + 1.5 > MixAdvisor.MaxAnalyzeSeconds) { ShowStatus("SONG TOO LONG TO ANALYSE (OVER 15 MIN)", true); return; }
        Song song;
        try { song = ProjectIO.Clone(Song); }
        catch { ShowStatus("MIX ANALYSIS FAILED", true); return; }
        var con = Console;
        _mixRunning = true;
        MixButton.IsEnabled = false;
        MixButton.Content = "MIX…";
        ShowStatus("ANALYSING THE MIX…");
        Task.Run(() => MixAdvisor.Analyze(song, con)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            _mixRunning = false;
            MixButton.IsEnabled = true;
            MixButton.Content = "MIX";
            if (t.IsFaulted)
            {
                ShowStatus("MIX ANALYSIS FAILED", true);
                StatusText.ToolTip = t.Exception?.GetBaseException().Message;
                return;
            }
            var a = t.Result;
            ShowStatus("MIX: " + MixAdvisor.StatusLine(a), a.LimiterOverdriven || a.ClippedSamples > 0);
            ShowOverlay("mix", "♪ MIX · " + song.Name, BuildMixPanel(a));
        }));
    }

    static string Db(double? v) => v is { } d ? d.ToString("0.0", CultureInfo.InvariantCulture) : "-";

    UIElement BuildMixPanel(RenderAnalysis a)
    {
        var warm = WarmBrush;
        bool hot = a.LimiterOverdriven || a.ClippedSamples > 0;

        // ---- headline numbers
        var head = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        void Stat(string label, string value, Brush brush, string tip)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 18, 4), ToolTip = tip };
            cell.Children.Add(new PixelText { Text = label, Foreground = Sky, PixelSize = 1, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 3) });
            cell.Children.Add(new PixelText { Text = value, Foreground = brush, HorizontalAlignment = HorizontalAlignment.Left });
            head.Children.Add(cell);
        }
        Stat("LOUDNESS", a.Lufs is { } l ? Db(l) + " LUFS" : "-", a.Lufs is < -20 or > -8 ? warm : Gold, "Integrated loudness (BS.1770). Typical masters sit at -14..-9 LUFS.");
        Stat("PEAK", Db(a.PeakDb) + " DB", a.ClippedSamples > 0 ? warm : Brushes.White, "Largest sample of the master in dBFS (0 = full scale)");
        Stat("CREST", Db(a.CrestDb) + " DB", Brushes.White, "Peak-to-RMS ratio: about 3 = crushed, 10..16 = dynamic");
        Stat("CLIPPED", a.ClippedSamples.ToString(CultureInfo.InvariantCulture), a.ClippedSamples > 0 ? warm : OkBrush, "Samples at full scale");
        Stat("LIMITER", a.LimiterMode == "lookahead" ? "LOOKAHEAD -" + Db(a.LimiterGainReductionDb) + " DB" : a.LimiterOverdriven ? "TANH · TOO HOT" : "TANH · OK",
            a.LimiterOverdriven ? warm : Brushes.White,
            a.LimiterMode == "lookahead" ? "Look-ahead limiter (FX): largest gain reduction" : string.Create(CultureInfo.InvariantCulture, $"Output soft clipper; the mix goes into it at {a.LimiterDrive:0.00} (1.00 = full scale, above 1.20 it audibly squashes). Switch the LIMITER on in FX for clean limiting."));
        if (a.CompressorGainReductionDb > 0)
            Stat("COMP", "-" + Db(a.CompressorGainReductionDb) + " DB", Brushes.White, "Largest gain reduction of the master compressor");

        // ---- track levels
        var tracks = new StackPanel { Width = 282, Margin = new Thickness(0, 0, 16, 8) };
        tracks.Children.Add(new PixelText { Text = "TRACK LEVELS (RMS)", Foreground = Gold, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 5) });
        foreach (var c in a.Channels)
        {
            if (c.Notes == 0 && c.RmsDb == null) continue;
            var color = PianoRoll.ChannelColors[c.Index % PianoRoll.ChannelColors.Length];
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1), Opacity = c.Muted ? 0.45 : 1 };
            row.Children.Add(new PixelText { Text = c.Name.Length > 8 ? c.Name[..8] : c.Name, Foreground = new SolidColorBrush(color), Width = 98, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left });
            double frac = c.RmsDb is { } r ? Math.Clamp((r + 60) / 60, 0, 1) : 0;
            var meter = new Border { Width = 120, Height = 12, Background = (Brush)FindResource("FieldBg"), BorderBrush = (Brush)FindResource("Paper"), BorderThickness = new Thickness(2), VerticalAlignment = VerticalAlignment.Center };
            meter.Child = new Border { Width = Math.Round(116 * frac), HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(color) };
            row.Children.Add(meter);
            row.Children.Add(new TextBlock { Text = c.Muted ? "muted" : c.RmsDb is { } r2 ? Db(r2) + " dB" : "silent", Width = 60, TextAlignment = TextAlignment.Right, FontSize = 11, Foreground = c.RmsDb == null && !c.Muted ? warm : Soft });
            row.ToolTip = $"{c.Name}: {c.Notes} notes, peak {Db(c.PeakDb)} dB, RMS {Db(c.RmsDb)} dB (its share of the mix, before effects and master)";
            tracks.Children.Add(row);
        }

        // ---- spectrum + hints
        var side = new StackPanel { Width = 300, Margin = new Thickness(0, 0, 0, 8) };
        side.Children.Add(new PixelText { Text = "SPECTRUM", Foreground = Gold, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 5) });
        var bars = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        string[] shortNames = { "SUB", "BASS", "LOMID", "MID", "HIMID", "PRES", "BRIL", "AIR" };
        double most = a.Spectrum.Count > 0 ? Math.Max(1, a.Spectrum.Max(b => b.Percent)) : 1;
        for (int i = 0; i < a.Spectrum.Count; i++)
        {
            var b = a.Spectrum[i];
            var col = new StackPanel { Width = 36, ToolTip = string.Create(CultureInfo.InvariantCulture, $"{b.Name}: {b.LowHz:0}-{b.HighHz:0} Hz, {b.Db:0.0} dB, {b.Percent:0.0} % of the energy") };
            var well = new Border { Width = 26, Height = 46, Background = (Brush)FindResource("FieldBg"), BorderBrush = (Brush)FindResource("Paper"), BorderThickness = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Left };
            well.Child = new Border { Height = Math.Round(42 * b.Percent / most), VerticalAlignment = VerticalAlignment.Bottom, Background = (Brush)FindResource("BtnGreen") };
            col.Children.Add(well);
            col.Children.Add(new PixelText { Text = i < shortNames.Length ? shortNames[i] : b.Name, PixelSize = 1, Foreground = Sky, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 3, 0, 0) });
            col.Children.Add(new TextBlock { Text = b.Percent.ToString("0", CultureInfo.InvariantCulture) + "%", FontSize = 10, Foreground = Soft, HorizontalAlignment = HorizontalAlignment.Left });
            bars.Children.Add(col);
        }
        side.Children.Add(bars);
        side.Children.Add(new PixelText { Text = "HINTS", Foreground = Gold, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 4) });
        foreach (string h in MixAdvisor.Hints(a))
            side.Children.Add(new TextBlock { Text = "• " + h, TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Foreground = hot && h.StartsWith("Master", StringComparison.Ordinal) ? warm : Brushes.White, Margin = new Thickness(0, 0, 0, 4) });
        foreach (string w in a.Warnings.Take(8))
            side.Children.Add(new TextBlock { Text = "! " + w, TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Gold, Margin = new Thickness(0, 0, 0, 3) });
        if (a.Warnings.Count > 8)
            side.Children.Add(new TextBlock { Text = $"! ... and {a.Warnings.Count - 8} more engine notes", FontSize = 11, Foreground = Gold });

        var columns = new WrapPanel();
        columns.Children.Add(tracks);
        columns.Children.Add(side);
        var all = new StackPanel();
        all.Children.Add(head);
        all.Children.Add(columns);
        return all;
    }
}
