using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Documents;
using ChipTuneStudio.App.Audio;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;
using Microsoft.Win32;

namespace ChipTuneStudio.App;

public partial class MainWindow : Window
{
    const string ProjectFilter = "ChipTune project (*.chiptune.json)|*.chiptune.json|All files (*.*)|*.*";
    const string OpenFilter = "Projects and MIDI files (*.chiptune.json;*.mid;*.midi)|*.chiptune.json;*.mid;*.midi|ChipTune project (*.chiptune.json)|*.chiptune.json|MIDI file (*.mid;*.midi)|*.mid;*.midi|All files (*.*)|*.*";

    public Song Song { get; private set; }
    public ConsoleTemplate Console { get; private set; }
    public string? ProjectPath { get; private set; }

    readonly AudioPlayer _audio = new();
    readonly DispatcherTimer _timer;
    readonly List<Border> _channelRows = new();
    readonly List<TextBlock> _channelCounts = new();
    readonly List<PixelText> _channelCursors = new();
    bool _updating, _dirty, _scriptVisible;
    /// <summary>Unsaved edits other than the script text (notes, settings, instruments): what a script run would overwrite.</summary>
    bool _handEdited;
    int _selectedChannel, _port = App.DefaultPort, _playGeneration;
    string _mcpToken = "";

    /// <summary>Runs Python song scripts (shared by the SCRIPT view and the run_python MCP tool).</summary>
    public ScriptService Scripts { get; }

    public MainWindow()
    {
        InitializeComponent();
        Scripts = new ScriptService(this);
        Console = Consoles.All[0];
        Song = ExampleSongs.Create(Console);

        ConsoleBox.ItemsSource = Consoles.All;
        NoteLenBox.ItemsSource = new[] { 1, 2, 3, 4, 6, 8, 12, 16 };
        NoteLenBox.SelectedItem = 2;


        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(30) };
        _timer.Tick += (_, _) => UpdatePlayhead();

        SizeChanged += (_, _) => UpdateResponsiveLayout();
        InitEditor();          // editor shortcuts first: step record only gets the keys they leave
        PreviewKeyDown += RecordKeyDown;
        InitSynthUi();
        Loaded += (_, _) =>
        {
            RefreshAll();
            SyncScriptBox();
            ShowView(false);
            DetectPython();
            RollScroll.ScrollToVerticalOffset(Roll.YOf(88));
            Commit("start");
        };
    }

    // ------------------------------------------------------------------ API used by the MCP tools

    /// <param name="dirty">True for a song that exists in no file yet (e.g. one a script just built): closing / NEW / OPEN then ask first.</param>
    public void LoadSong(Song song, string? path, bool dirty = false)
    {
        StopPlayback();
        var con = Consoles.Get(song.ConsoleId);
        while (song.Channels.Count < con.Channels.Length)
            song.Channels.Add(new Channel { Name = con.Channels[song.Channels.Count].Name, Instrument = song.Instruments.FirstOrDefault()?.Id ?? 1 });
        var previous = (Song, Console, ProjectPath, _dirty, _handEdited, _selectedChannel);
        Song = song;
        Console = con;
        ProjectPath = path;
        _dirty = dirty;
        _handEdited = false;
        _selectedChannel = 0;
        try
        {
            RefreshAll();
            SyncScriptBox();
        }
        catch
        {
            // never leave a half-installed song behind: put the previous one back
            (Song, Console, ProjectPath, _dirty, _handEdited, _selectedChannel) = previous;
            try { RefreshAll(); SyncScriptBox(); } catch { }
            throw;
        }
        StatusText.Text = "";
        if (_overlayKind == "mix") CloseOverlay(); // it showed the previous song
        Roll.Marker = 0; Roll.LoopFrom = Roll.LoopTo = 0;
        UpdatePlayTip();
        Commit("load " + song.Name, load: true);
    }

    /// <summary>Call after any programmatic change to the song.</summary>
    public void SongEdited() => SongEdited("edit");

    /// <param name="label">What changed, for the undo history.</param>
    public void SongEdited(string label)
    {
        _dirty = true;
        _handEdited = true;
        RefreshAll();
        Commit(label);
    }

    public void MarkSaved(string path)
    {
        ProjectPath = path;
        _dirty = false;
        _handEdited = false;
        UpdateTitle();
    }

    /// <summary>Render on a worker thread (long polyphonic songs take seconds), then start playing. Returns immediately.</summary>
    /// <param name="toStep">End of the range to play (exclusive); -1 = the end of the song.</param>
    /// <param name="loopOverride">Repeat regardless of the song's LOOP flag (a loop range).</param>
    public void StartPlayback(int fromStep, int toStep = -1, bool? loopOverride = null)
    {
        int generation = ++_playGeneration;
        _rendering = false;
        _audio.Stop();
        _timer.Stop();
        Playhead.Visibility = Visibility.Collapsed;
        if (Song.DurationSeconds > SongValidator.MaxSeconds)
        {
            PlayButton.Content = "▶ PLAY";
            ShowStatus("SONG TOO LONG TO PLAY (OVER 60 MIN)", true);
            return;
        }
        Song song;
        try { song = ProjectIO.Clone(Song); }
        catch
        {
            // the caller reports it (a message box for the PLAY button, an error result for the MCP tool)
            PlayButton.Content = "▶ PLAY";
            ShowStatus("PLAYBACK FAILED", true);
            throw;
        }
        var con = Console;
        bool loop = loopOverride ?? Song.Loop;
        LoopBox.IsChecked = Song.Loop;
        PlayButton.Content = "RENDERING…";
        _rendering = true;
        Task.Run(() => AudioPlayer.Render(song, con, fromStep, loop, toStep)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            if (generation != _playGeneration) return; // stopped or restarted meanwhile
            _rendering = false;
            if (t.IsFaulted)
            {
                PlayButton.Content = "▶ PLAY";
                ShowStatus("PLAYBACK FAILED", true);
                MessageBox.Show(this, t.Exception?.GetBaseException().Message ?? "Playback failed", "ChipTune Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try { _audio.PlayRendered(t.Result, song, fromStep, loop, toStep); }
            catch (Exception ex)
            {
                PlayButton.Content = "▶ PLAY";
                MessageBox.Show(this, ex.Message, "ChipTune Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Playhead.Height = Roll.Height;
            Playhead.Visibility = Visibility.Visible;
            PlayButton.Content = "▶ REPLAY";
            _timer.Start();
        }));
    }

    public void StopPlayback()
    {
        _playGeneration++;
        _rendering = false;
        _audio.Stop();
        _timer.Stop();
        Playhead.Visibility = Visibility.Collapsed;
        PlayButton.Content = "▶ PLAY";
    }

    public void SetMcpStatus(bool ok, int port, string? error, bool stdio, string token)
    {
        _port = port;
        _mcpToken = token;
        McpDot.Foreground = ok ? Brushes.LimeGreen : Brushes.OrangeRed;
        McpText.Text = ok
            ? $"MCP server for Claude is running at http://localhost:{port}/mcp" + (stdio ? "  (+ stdio)" : "")
            : $"MCP HTTP server could not start on port {port}: {error}" + (stdio ? "  (stdio transport active)" : "");
    }

    // ------------------------------------------------------------------ UI refresh

    void UpdateTitle()
    {
        Title = $"{Song.Name}{(_dirty ? " *" : "")} - {Console.Name} - ChipTune Studio";
        SongTitle.Text = "♪ " + Song.Name + (_dirty ? " *" : "");
        ConsoleTitle.Text = Console.Name;
    }

    void RefreshAll()
    {
        _updating = true;
        try
        {
            UpdateTitle();
            ConsoleBox.SelectedItem = Console;
            EraText.Text = $"★ {Console.Era} · {Console.Year}";
            EchoBox.ToolTip = Console.HasEcho ? "Echo / delay effect" : "This console has no echo";
            ChipText.Text = $"{Console.Chip}\n{Console.Description}";
            ChipText.ToolTip = new TextBlock { Text = $"{Console.Chip}\n\n{Console.Description}\n\n{Console.Tips}", TextWrapping = TextWrapping.Wrap, MaxWidth = 520 };
            BpmBox.Text = Song.Bpm.ToString("0.##", CultureInfo.InvariantCulture);
            LengthBox.Text = Song.LengthSteps.ToString();
            SpbBox.Text = Song.StepsPerBeat.ToString();
            LoopBox.IsChecked = Song.Loop;
            EchoBox.IsEnabled = Console.HasEcho;
            EchoBox.IsChecked = Console.HasEcho && Song.EchoEnabled;
            _selectedChannel = Math.Clamp(_selectedChannel, 0, Math.Max(0, Song.Channels.Count - 1));
            RebuildChannels();
            RebuildInstruments();
            Roll.Song = Song;
            Roll.Console = Console;
            Roll.SelectedChannel = _selectedChannel;
            Roll.Refresh();
            Playhead.Height = Roll.Height;
            RefreshSynthUi();
            RefreshEditor();
        }
        finally { _updating = false; }
    }

    void RebuildChannels()
    {
        ChannelPanel.Children.Clear();
        _channelRows.Clear();
        _channelCounts.Clear();
        _channelCursors.Clear();
        for (int i = 0; i < Song.Channels.Count; i++)
        {
            int index = i;
            var ch = Song.Channels[i];
            var color = PianoRoll.ChannelColors[i % PianoRoll.ChannelColors.Length];

            var cursor = new PixelText { Text = "▶", Foreground = (Brush)FindResource("Gold"), Margin = new Thickness(0, 0, 5, 0) };
            var name = new PixelText { Text = ch.Name, Foreground = new SolidColorBrush(color), HorizontalAlignment = HorizontalAlignment.Left };
            var mute = new CheckBox { Content = "MUTE", IsChecked = ch.Muted, Margin = new Thickness(6, 0, 0, 0) };
            mute.Click += (_, _) => { ch.Muted = mute.IsChecked == true; _dirty = true; _handEdited = true; UpdateTitle(); Roll.InvalidateVisual(); Commit(ch.Muted ? "mute " + ch.Name : "unmute " + ch.Name); };
            var head = new DockPanel();
            DockPanel.SetDock(mute, Dock.Right);
            DockPanel.SetDock(cursor, Dock.Left);
            head.Children.Add(mute);
            int poly = i < Console.Channels.Length ? Console.Channels[i].Polyphony : 1;
            if (poly > 1)
            {
                var badge = new PixelText { Text = "POLY " + poly, Foreground = (Brush)FindResource("Sky"), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = $"Polyphonic track: up to {poly} notes at once (chords)" };
                DockPanel.SetDock(badge, Dock.Right);
                head.Children.Add(badge);
            }
            head.Children.Add(cursor);
            head.Children.Add(name);

            var instrument = new ComboBox { ItemsSource = Song.Instruments, SelectedItem = Song.FindInstrument(ch.Instrument), Margin = new Thickness(0, 5, 0, 0) };
            instrument.SelectionChanged += (_, _) =>
            {
                if (_updating || instrument.SelectedItem is not Instrument ins) return;
                ch.Instrument = ins.Id; _dirty = true; _handEdited = true; UpdateTitle();
                Commit("change instrument of " + ch.Name);
            };
            var volLabel = new PixelText { Text = "VOL", Foreground = (Brush)FindResource("Sky"), Margin = new Thickness(0, 0, 6, 0) };
            var volume = new Slider { Minimum = 0, Maximum = ch.Volume > 1 ? Math.Max(2, Math.Ceiling(ch.Volume)) : 1, Value = double.IsFinite(ch.Volume) ? ch.Volume : 1, Width = 96, ToolTip = ch.Volume > 1 ? "Channel volume (this track is boosted above 1, so the gauge has a wider range)" : "Channel volume", VerticalAlignment = VerticalAlignment.Center };
            volume.ValueChanged += (_, _) => { if (_updating) return; ch.Volume = volume.Value; MarkEdited("change volume of " + ch.Name); };
            var count = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xC4, 0xF8)), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right };
            var second = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            DockPanel.SetDock(volLabel, Dock.Left);
            DockPanel.SetDock(volume, Dock.Left);
            second.Children.Add(volLabel);
            second.Children.Add(volume);
            second.Children.Add(count);

            var stack = new StackPanel();
            stack.Children.Add(head);
            stack.Children.Add(instrument);
            stack.Children.Add(second);
            AddSynthRows(stack, ch);
            var row = new Border
            {
                Child = stack, Padding = new Thickness(7, 7, 7, 8), Margin = new Thickness(0, 0, 4, 5), CornerRadius = new CornerRadius(3),
                BorderBrush = new SolidColorBrush(color), BorderThickness = new Thickness(4, 0, 0, 0), Cursor = Cursors.Hand,
            };
            row.PreviewMouseLeftButtonDown += (_, _) => SelectChannel(index);
            _channelRows.Add(row);
            _channelCounts.Add(count);
            _channelCursors.Add(cursor);
            ChannelPanel.Children.Add(row);
        }
        UpdateCounts();
        HighlightChannel();
    }

    void UpdateCounts()
    {
        for (int i = 0; i < _channelCounts.Count && i < Song.Channels.Count; i++)
            _channelCounts[i].Text = $"{Song.Channels[i].Notes.Count} notes";
    }

    void HighlightChannel()
    {
        for (int i = 0; i < _channelRows.Count; i++)
        {
            bool on = i == _selectedChannel;
            _channelRows[i].Background = new SolidColorBrush(on ? Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x60, 0x08, 0x08, 0x30));
            _channelCursors[i].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    void SelectChannel(int index)
    {
        if (index == _selectedChannel) return;
        _selectedChannel = index;
        Roll.SelectedChannel = index;
        Roll.InvalidateVisual();
        VelLane.InvalidateVisual();
        HighlightChannel();
        RefreshAutomationStrip();
        UpdateHint();
    }

    void UpdatePlayhead()
    {
        if (_audio.CurrentStep is not { } step) { StopPlayback(); return; }
        double x = Roll.XOf(step), left = RollScroll.HorizontalOffset;
        // follow the playhead, but never pull the view away from under a drag
        if (!Roll.IsDragging && (x < left + PianoRoll.Gutter || x > left + RollScroll.ViewportWidth - 40))
        {
            RollScroll.ScrollToHorizontalOffset(Math.Max(0, x - PianoRoll.Gutter - 60));
            left = Math.Max(0, x - PianoRoll.Gutter - 60);
        }
        Playhead.Margin = new Thickness(x, 0, 0, 0);
        Playhead.Visibility = x < left + PianoRoll.Gutter - 1 ? Visibility.Hidden : Visibility.Visible; // not across the keyboard column
    }

    // ------------------------------------------------------------------ helpers

    void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "ChipTune Studio", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    bool ConfirmDiscard() =>
        !_dirty || MessageBox.Show(this, "Discard unsaved changes to the current song?", "ChipTune Studio",
            MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;

    void CopyToClipboard(string text, string what)
    {
        Try(() =>
        {
            Clipboard.SetText(text);
            MessageBox.Show(this, $"{what} copied to the clipboard:\n\n{text}", "ChipTune Studio", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    // ------------------------------------------------------------------ event handlers

    void SynthDemo_Click(object sender, RoutedEventArgs e)
    {
        if (ConfirmDiscard()) LoadSong(ExampleSongs.CreateShowcase(), null);
    }

    void New_Click(object sender, RoutedEventArgs e) => NewSong(false);
    void Example_Click(object sender, RoutedEventArgs e) => NewSong(true);

    void NewSong(bool demo)
    {
        if (ConsoleBox.SelectedItem is not ConsoleTemplate con || !ConfirmDiscard()) return;
        LoadSong(demo ? ExampleSongs.Create(con) : con.CreateSong(), null);
    }

    void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return;
        var dlg = new OpenFileDialog { Filter = OpenFilter };
        if (dlg.ShowDialog(this) != true) return;
        if (IsMidiPath(dlg.FileName)) { Try(() => OpenMidi(dlg.FileName)); return; }
        Try(() =>
        {
            // the same validation as the load_project tool: a hand-edited or foreign file must not reach the editor unchecked
            var warnings = new List<string>();
            var notes = new List<string>(); // features the console ignores etc.: not repairs, the MIX panel lists them
            var song = SongValidator.Repair(ProjectIO.Load(dlg.FileName) ?? throw new InvalidDataException("The file contains no song."), warnings, hints: notes);
            LoadSong(song, dlg.FileName, dirty: warnings.Count > 0);
            if (warnings.Count == 0)
            {
                if (notes.Count > 0) ShowStatus($"OPENED · {notes.Count} ENGINE NOTE{(notes.Count == 1 ? "" : "S")} (SEE MIX)", true);
                return;
            }
            ShowStatus("OPENED WITH REPAIRS", true);
            MessageBox.Show(this,
                "Some things in this project file were repaired while opening it (SAVE keeps the repaired version):\n\n- " +
                string.Join("\n- ", warnings.Take(12)) + (warnings.Count > 12 ? $"\n- ... and {warnings.Count - 12} more" : ""),
                "ChipTune Studio", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectPath == null) { SaveAs_Click(sender, e); return; }
        Try(() => { ProjectIO.Save(Song, ProjectPath); MarkSaved(ProjectPath); });
    }

    void SaveAs_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = ProjectFilter, FileName = Song.Name + ".chiptune.json" };
        if (dlg.ShowDialog(this) == true) Try(() => { ProjectIO.Save(Song, dlg.FileName); MarkSaved(dlg.FileName); });
    }

    async void Export_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Filter = "WAV audio (*.wav)|*.wav|MP3 audio (*.mp3)|*.mp3|MIDI file - notes only (*.mid)|*.mid", FileName = SafeFileName(Song.Name), AddExtension = true, DefaultExt = ".wav",
            InitialDirectory = ProjectPath != null ? Path.GetDirectoryName(ProjectPath) : Directory.Exists(StudioPaths.Workspace) ? StudioPaths.Workspace : null,
        };
        if (dlg.ShowDialog(this) != true) return;
        string path = dlg.FileName;
        string format = path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ? "mp3"
            : path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ? "wav"
            : IsMidiPath(path) ? "mid"
            : dlg.FilterIndex == 2 ? "mp3" : dlg.FilterIndex == 3 ? "mid" : "wav";
        if (format == "mid" && path.EndsWith(".midi", StringComparison.OrdinalIgnoreCase)) path = path[..^1];
        if (!path.EndsWith("." + format, StringComparison.OrdinalIgnoreCase)) path += "." + format;

        var song = ProjectIO.Clone(Song);
        var con = Console;
        ExportButton.IsEnabled = false;
        ExportButton.Content = "EXPORTING…";
        ShowStatus($"EXPORTING {format.ToUpperInvariant()}…");
        try
        {
            // render + encode off the UI thread so the window stays alive on long songs
            var info = await Task.Run(() =>
            {
                if (format == "mp3" && !Mp3Encoder.IsAvailable(out string? reason))
                    throw new InvalidOperationException("MP3 export is not available on this PC.\n\n" + reason + "\n\nYou can still export a WAV file.");
                return AudioExport.Export(song, con, path, format);
            });
            ShowStatus(info.Midi != null ? $"EXPORTED {Path.GetFileName(info.Path)} · {info.Midi.Notes} NOTES" : $"EXPORTED {Path.GetFileName(info.Path)} · {info.Seconds.ToString("0.0", CultureInfo.InvariantCulture)} S");
        }
        catch (Exception ex)
        {
            ShowStatus("EXPORT FAILED", true);
            MessageBox.Show(this, ex.Message, "ChipTune Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            ExportButton.Content = "EXPORT";
            ExportButton.IsEnabled = true;
        }
    }

    static string SafeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "song" : name.Trim();
    }

    // ------------------------------------------------------------------ status line + python indicator

    /// <summary>Short message at the top right of the centre panel (pixel font: upper case).</summary>
    public void ShowStatus(string text, bool error = false)
    {
        StatusText.ToolTip = null;
        StatusText.Text = text.Length > 60 ? text[..59] + "…" : text;
        StatusText.Foreground = error ? WarmBrush : (Brush)FindResource("Sky");
    }

    void DetectPython()
    {
        // Locating the interpreter can take a few seconds the first time (network drives are mirrored locally): keep it off the UI thread.
        Task.Run(() => (Scripts.Host, Scripts.HostProblem)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            var (host, problem) = t.IsFaulted ? (null, t.Exception?.GetBaseException().Message) : t.Result;
            if (host != null)
            {
                var parts = host.Version.Split('.');
                PyText.Text = "PY " + (parts.Length >= 2 ? parts[0] + "." + parts[1] : host.Version) + " ♥";
                PyText.Foreground = Brushes.LimeGreen;
                PyText.ToolTip = $"Python {host.Version} ({host.Source})\n{host.PythonExe}\nLibrary: {host.LibraryDir}\nWorkspace: {StudioPaths.Workspace}";
            }
            else
            {
                PyText.Text = "PY MISSING";
                PyText.Foreground = Brushes.OrangeRed;
                PyText.ToolTip = "Python scripts cannot run: " + problem;
            }
        }));
    }

    // ------------------------------------------------------------------ views: PIANO ROLL / SCRIPT

    static readonly Brush WarmBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x70));
    static readonly Brush OutBrush = new SolidColorBrush(Color.FromRgb(0xD8, 0xE0, 0xFF));
    static readonly Brush DimBrush = new SolidColorBrush(Color.FromRgb(0x90, 0x9C, 0xD8));
    static readonly Brush OkBrush = new SolidColorBrush(Color.FromRgb(0x7C, 0xF0, 0x9C));

    void RollTab_Click(object sender, RoutedEventArgs e) => ShowView(false);
    void ScriptTab_Click(object sender, RoutedEventArgs e) => ShowView(true);

    /// <summary>
    /// In a narrow window the SCRIPT view would be left with a ~300 px wide editor, so the instrument panel
    /// steps aside while a script is being edited (it returns in the PIANO ROLL view or when the window is widened).
    /// </summary>
    void UpdateResponsiveLayout()
    {
        const double narrow = 1180;
        InstrumentPanel.Visibility = _scriptVisible && ActualWidth < narrow ? Visibility.Collapsed : Visibility.Visible;
        LayoutOverlay();
    }

    public void ShowView(bool script)
    {
        _scriptVisible = script;
        ScriptView.Visibility = script ? Visibility.Visible : Visibility.Collapsed;
        RollView.Visibility = script ? Visibility.Collapsed : Visibility.Visible;
        var gold = (Brush)FindResource("Gold");
        RollTab.Foreground = script ? Brushes.White : gold;
        ScriptTab.Foreground = script ? gold : Brushes.White;
        RollTab.Opacity = script ? 0.7 : 1;
        ScriptTab.Opacity = script ? 1 : 0.7;
        UpdateResponsiveLayout();
        if (script)
        {
            UpdateScriptTab(false);
            ScriptBox.Focus();
        }
    }

    /// <summary>The SCRIPT tab shows "…" while a script runs and "!" when a run the user has not looked at yet failed.</summary>
    void UpdateScriptTab(bool attention) =>
        ScriptTab.Content = Scripts.IsRunning ? "SCRIPT …" : attention && !_scriptVisible ? "SCRIPT !" : "SCRIPT";

    /// <summary>Show the song's script in the editor (after a song was loaded) without marking the project dirty.</summary>
    void SyncScriptBox() => SetScriptText(Song.Script ?? "");

    void SetScriptText(string text)
    {
        text = text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        if (ScriptBox.Text == text) return;
        bool was = _updating;
        _updating = true;
        try { ScriptBox.Text = text; }
        finally { _updating = was; }
    }

    void ScriptBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating) return;
        string text = ScriptBox.Text.Replace("\r\n", "\n");
        Song.Script = string.IsNullOrWhiteSpace(text) ? null : text;
        if (!_dirty) { _dirty = true; UpdateTitle(); }
    }

    void ScriptBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5) { ScriptRun_Click(sender, e); e.Handled = true; return; }
        if (e.Key != Key.Tab || Keyboard.Modifiers != ModifierKeys.None || ScriptBox.IsReadOnly) return;
        // Tab inserts four spaces (Python indentation)
        int caret = ScriptBox.SelectionStart;
        ScriptBox.SelectedText = "    ";
        ScriptBox.SelectionLength = 0;
        ScriptBox.SelectionStart = caret + 4;
        e.Handled = true;
    }

    void AppendOutput(string text, Brush brush, bool bold = false)
    {
        if (string.IsNullOrEmpty(text)) return;
        var doc = ScriptOutput.Document;
        if (doc.Blocks.Count > 400) doc.Blocks.Remove(doc.Blocks.FirstBlock);
        if (text.Length > 30_000) text = text[..20_000] + "\n[… output shortened …]\n" + text[^10_000..];
        var p = new Paragraph(new Run(text.TrimEnd('\r', '\n'))) { Margin = new Thickness(0), Foreground = brush };
        if (bold) p.FontWeight = FontWeights.Bold;
        doc.Blocks.Add(p);
        Dispatcher.BeginInvoke(ScriptOutput.ScrollToEnd, DispatcherPriority.Background);
    }

    /// <summary>Called by ScriptService (UI thread) when a script starts - from the RUN button or from Claude's run_python.</summary>
    public void ScriptRunStarted(string code, string origin)
    {
        if (origin != "STUDIO") SetScriptText(code); // show what Claude is running
        ScriptOutput.Document.Blocks.Clear();
        AppendOutput($"▶ {origin} · {DateTime.Now:HH:mm:ss} · running {code.Replace("\r\n", "\n").Split('\n').Length} lines…", DimBrush);
        RunButton.IsEnabled = false;
        RunButton.Content = "RUNNING…";
        ScriptStopButton.IsEnabled = true;
        // The editor is locked while a run is in flight: text typed now would be lost when the song loads
        // (and, during one of Claude's runs, would be written into the song as if it were its script).
        ScriptBox.IsReadOnly = true;
        ScriptTemplateButton.IsEnabled = ScriptOpenButton.IsEnabled = false;
        ShowStatus("SCRIPT: RUNNING…");
        ScriptTab.Content = "SCRIPT …";
    }

    /// <summary>Called by ScriptService (UI thread) when the script has exited and the studio starts on its saves / exports.</summary>
    public void ScriptExporting(int files)
    {
        RunButton.Content = "EXPORTING…";
        AppendOutput($"the script has finished; writing {files} file{(files == 1 ? "" : "s")}… (CANCEL skips the rest)", DimBrush);
        ShowStatus("SCRIPT: EXPORTING…");
    }

    /// <summary>
    /// A run that did not load a song must leave the editor showing the song's own script (what get_script and SAVE use),
    /// not the text of a script Claude ran that failed, only exported, or ran with load:false.
    /// </summary>
    void RestoreScriptBox(string? sessionDir)
    {
        if (ScriptBox.Text.Replace("\r\n", "\n") == (Song.Script ?? "").Replace("\r\n", "\n")) return;
        SyncScriptBox();
        AppendOutput("(no song was loaded: the editor shows this song's own script again" +
                     (sessionDir != null ? "; the script that ran is kept in " + Path.Combine(sessionDir, "script.py") : "") + ")", DimBrush);
    }

    /// <summary>A run that never got as far as starting Python (bad path, another script running...).</summary>
    public void ScriptRunFailedToStart(ScriptRunOutcome o)
    {
        AppendOutput(o.Error ?? "The script could not be started.", WarmBrush);
        if (!Scripts.IsRunning)
        {
            ResetRunButtons();
            RestoreScriptBox(null);
        }
        UpdateScriptTab(true);
    }

    void ResetRunButtons()
    {
        RunButton.IsEnabled = true;
        RunButton.Content = "▶ RUN";
        ScriptStopButton.IsEnabled = false;
        ScriptBox.IsReadOnly = false;
        ScriptTemplateButton.IsEnabled = ScriptOpenButton.IsEnabled = true;
    }

    /// <summary>Called by ScriptService (UI thread) when a script has finished and its results were applied.</summary>
    public void ScriptRunFinished(ScriptRunOutcome o)
    {
        ResetRunButtons();
        // the script's own run time, plus the studio's save/export time when that was noticeable
        string secs = o.Seconds.ToString("0.0", CultureInfo.InvariantCulture) + " S" +
                      (o.ApplySeconds >= 1 ? " + " + o.ApplySeconds.ToString("0.0", CultureInfo.InvariantCulture) + " S" : "");
        AppendOutput(o.Stdout, OutBrush);
        AppendOutput(o.Stderr, WarmBrush);
        if (o.Error != null) AppendOutput(o.Error, WarmBrush);
        foreach (string w in o.Warnings) AppendOutput("warning: " + w, (Brush)FindResource("Gold"));
        foreach (string s in o.Saved) AppendOutput("saved " + s, OkBrush);
        foreach (var x in o.Exported)
            AppendOutput(string.Create(CultureInfo.InvariantCulture, $"exported {x.Path}  ({x.Seconds:0.0} s, {x.Bytes / 1024.0:0} KB)"), OkBrush);

        string state;
        bool bad = !o.Ok;
        if (o.Cancelled) state = "STOPPED";
        else if (o.TimedOut) state = "TIMED OUT · " + secs;
        else if (!o.Ok) state = o.ExitCode > 0 ? $"FAILED (EXIT {o.ExitCode}) · {secs}" : "FAILED";
        else if (o.SongLoaded) state = $"LOADED {o.LoadedSongName} · {secs}";
        else state = "DONE · " + secs;
        if (state.Length > 44) state = state[..43] + "…";
        if (!o.SongLoaded) RestoreScriptBox(o.SessionDir);
        AppendOutput(state, bad ? WarmBrush : OkBrush, true);
        ShowStatus("SCRIPT: " + state, bad);
        UpdateScriptTab(bad);
    }

    async void ScriptRun_Click(object sender, RoutedEventArgs e)
    {
        if (Scripts.IsRunning) return;
        string code = ScriptBox.Text.Replace("\r\n", "\n");
        if (string.IsNullOrWhiteSpace(code))
        {
            AppendOutput("The editor is empty - press TEMPLATE for a starter script.", (Brush)FindResource("Gold"));
            return;
        }
        // A script that loads a song replaces the one in the editor: ask when that would throw away edits made by hand
        // (the script text itself does not count - it is what is about to run).
        if (_handEdited && MessageBox.Show(this,
                "The song has unsaved changes made outside the script (notes, settings or instruments).\n" +
                "A script that loads a song replaces them.\n\nRun the script anyway?",
                "ChipTune Studio", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        // RunAsync does its work on worker threads and reports back through ScriptRunStarted/Finished.
        await Scripts.RunAsync(new ScriptRunOptions { Code = code, TimeoutSeconds = 300, Origin = "STUDIO" });
    }

    void ScriptStop_Click(object sender, RoutedEventArgs e) => Scripts.Cancel();

    async void ScriptTemplate_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(ScriptBox.Text) &&
            MessageBox.Show(this, "Replace the script in the editor with a starter template?", "ChipTune Studio", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        var con = ConsoleBox.SelectedItem as ConsoleTemplate ?? Console;
        bool hasPackage = await Task.Run(() => Scripts.HasPackage);
        if (ScriptBox.IsReadOnly) return;   // a script started running meanwhile
        ScriptBox.Text = ScriptTemplates.For(con, hasPackage).Replace("\n", Environment.NewLine);
        ScriptBox.Focus();
    }

    void ScriptOpen_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Python script (*.py)|*.py|All files (*.*)|*.*" };
        if (Directory.Exists(StudioPaths.Workspace)) dlg.InitialDirectory = StudioPaths.Workspace;
        if (dlg.ShowDialog(this) == true) Try(() => ScriptBox.Text = File.ReadAllText(dlg.FileName).Replace("\r\n", "\n").Replace("\n", Environment.NewLine));
    }

    void ScriptSave_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "Python script (*.py)|*.py", FileName = SafeFileName(Song.Name) + ".py" };
        if (Directory.Exists(StudioPaths.Workspace)) dlg.InitialDirectory = StudioPaths.Workspace;
        if (dlg.ShowDialog(this) == true)
            Try(() =>
            {
                File.WriteAllText(dlg.FileName, ScriptBox.Text.Replace("\r\n", "\n"));
                ShowStatus("SAVED " + Path.GetFileName(dlg.FileName));
            });
    }
    void Play_Click(object sender, RoutedEventArgs e) => Try(PlayFromMarker);
    void Stop_Click(object sender, RoutedEventArgs e) => StopPlayback();

    void Box_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Settings_Changed(sender, e);
    }

    void Settings_Changed(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        // "NaN" and "Infinity" parse as doubles, but a non-finite tempo cannot be saved, cloned or rendered
        if (double.TryParse(BpmBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double bpm) && double.IsFinite(bpm))
            Song.Bpm = Math.Clamp(bpm, 20, SongValidator.MaxBpm);
        else
            BpmBox.Text = Song.Bpm.ToString("0.##", CultureInfo.InvariantCulture);
        if (int.TryParse(LengthBox.Text, out int len)) Song.LengthSteps = Math.Clamp(len, 1, SongValidator.MaxSteps);
        if (int.TryParse(SpbBox.Text, out int spb)) Song.StepsPerBeat = Math.Clamp(spb, 1, SongValidator.MaxStepsPerBeat);
        Song.Loop = LoopBox.IsChecked == true;
        if (Console.HasEcho) Song.EchoEnabled = EchoBox.IsChecked == true;
        _dirty = true;
        _handEdited = true;
        UpdateTitle();
        Roll.Refresh();
        Playhead.Height = Roll.Height;
        RefreshEditor();
        Commit("change song settings");
    }

    void NoteLen_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (NoteLenBox.SelectedItem is int len) Roll.DefaultLength = len;
        Roll.InvalidateVisual();
    }

    void Instrument_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (_updating) return;
        if (SelectedInstrument is { } ins) _selectedInstrumentId = ins.Id;
        ShowInstrument();
    }

    void InstrumentApply_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        if (SelectedInstrument is not { } old) return;
        int at = Song.Instruments.IndexOf(old);
        if (at < 0) return;
        var edited = JsonSerializer.Deserialize<Instrument>(InstrumentJson.Text, ProjectIO.Options) ?? throw new InvalidDataException("Empty instrument");
        if (edited.Fm is { Operators: null }) throw new InvalidDataException("fm.operators must be a list");
        if (edited.Dx is { Operators: null }) throw new InvalidDataException("dx.operators must be a list of 6 operators");
        if (edited.Analog is { Oscillators: null }) throw new InvalidDataException("analog.oscillators must be a list of 1..3 oscillators");
        edited.Id = old.Id;
        KeepSampleData(edited, old);
        // nested filter / unison / dx blocks are kept as typed; values outside their ranges are clamped
        bool clamped = SongValidator.RepairInstrument(edited);
        Song.Instruments[at] = edited;
        SongEdited();
        var notes = SynthFeatures.FindWarnings(Song, Console).Where(w => w.StartsWith($"instrument {edited.Id} ", StringComparison.Ordinal)).ToList();
        if (notes.Count > 0) { ShowStatus("APPLIED · " + notes[0][(notes[0].IndexOf(':') + 1)..].Trim(), true); StatusText.ToolTip = string.Join("\n", notes); }
        else { ShowStatus(clamped ? "APPLIED · OUT-OF-RANGE VALUES CLAMPED" : "APPLIED " + edited.Name, clamped); StatusText.ToolTip = null; }
    });

    void InstrumentDuplicate_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        if (SelectedInstrument is not { } src) return;
        var copy = JsonSerializer.Deserialize<Instrument>(JsonSerializer.Serialize(src, ProjectIO.Options), ProjectIO.Options)!;
        copy.Id = Song.Instruments.Max(i => i.Id) + 1;
        copy.Name = src.Name + " copy";
        Song.Instruments.Add(copy);
        SongEdited();
        SelectInstrument(copy.Id);
    });

    void InstrumentAudition_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        if (SelectedInstrument is not { } ins) return;
        StopPlayback();
        int pitch = ins.DefaultNote ?? 60;
        if (ins.DefaultNote == null && _selectedChannel < Console.Channels.Length)
        {
            var spec = Console.Channels[_selectedChannel];
            while (pitch < spec.MinNote) pitch += 12;
            while (pitch > spec.MaxNote) pitch -= 12;
        }
        _audio.Audition(Song, Console, _selectedChannel, pitch, ins.Id);
    });

    void InstrumentUse_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedInstrument is not { } ins) return;
        Song.Channels[_selectedChannel].Instrument = ins.Id;
        SongEdited();
    }

    void CopyClaudeCode_Click(object sender, RoutedEventArgs e) =>
        CopyToClipboard($"claude mcp add --transport http chiptune-studio http://localhost:{_port}/mcp --header \"Authorization: Bearer {_mcpToken}\"", "Claude Code command");

    void CopyClaudeDesktop_Click(object sender, RoutedEventArgs e)
    {
        string exe = (Environment.ProcessPath ?? "ChipTuneStudio.exe").Replace("\\", "\\\\");
        // The stdio process finds this window through the port, so a non-default port must be passed on.
        string args = _port == App.DefaultPort ? "\"--mcp-stdio\"" : $"\"--mcp-stdio\", \"--port\", \"{_port}\"";
        CopyToClipboard(
            "{\n  \"mcpServers\": {\n    \"chiptune-studio\": {\n      \"command\": \"" + exe + "\",\n      \"args\": [" + args + "]\n    }\n  }\n}",
            "Claude Desktop config (merge into claude_desktop_config.json)");
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!ConfirmDiscard()) { e.Cancel = true; return; }
        Scripts.Cancel();
        _playGeneration++;
        _audio.Stop();
        CloseMidiIn();
        base.OnClosing(e);
    }
}
