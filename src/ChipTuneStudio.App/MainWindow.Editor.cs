using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App;

// The hand-editing workflow around the piano roll: undo / redo of every change to the song, the editor commands with
// their keyboard shortcuts (one registry that also feeds the F1 overlay and the context menu), copy / paste, zoom, the
// transport (play from the marker, loop range) and the hint line.
//
// Extension points:
//   RegisterCommand(...)  - add a command with shortcuts; it shows up in the F1 overlay automatically
//   Commit(label, key)    - call after any change to the song to make it one undo step (SongEdited / MarkEdited do)
//   Roll.Tool / Roll.View - the roll's tool and viewport model; other editors (a drum grid) can share Roll.Selection
public partial class MainWindow
{
    // ------------------------------------------------------------------ undo / redo

    /// <summary>The whole song as JSON, with the (large, immutable) sample data kept by reference instead of in the text.</summary>
    sealed record SongSnapshot(string Json, SampleData?[] Samples, string? Path, int Epoch, StarterBeat Beat);

    readonly UndoHistory<SongSnapshot> _history = new(100);
    SongSnapshot? _present;
    int _epochCounter;
    bool _restoring;
    string? _toolLabel, _nextMergeKey;

    static SampleData CopySample(SampleData s) => new()
    {
        Name = s.Name, Rate = s.Rate, RootNote = s.RootNote, FineTuneCents = s.FineTuneCents, LoopStart = s.LoopStart, LoopEnd = s.LoopEnd, Data = s.Data,
    };

    SongSnapshot? Snapshot(int epoch)
    {
        var instruments = Song.Instruments;
        var stash = new SampleData?[instruments.Count];
        for (int i = 0; i < stash.Length; i++) { stash[i] = instruments[i]?.Sample; if (stash[i] != null) instruments[i].Sample = null; }
        try
        {
            string json = ProjectIO.ToJson(Song);
            return new SongSnapshot(json, stash.Select(s => s == null ? null : CopySample(s)).ToArray(), ProjectPath, epoch, _starterBeat);
        }
        catch (Exception) { return null; } // a song that cannot be serialised (non-finite number): no undo step, never a crash
        finally
        {
            for (int i = 0; i < stash.Length; i++) if (stash[i] != null) instruments[i].Sample = stash[i];
        }
    }

    static bool Same(SongSnapshot a, SongSnapshot b)
    {
        if (a.Epoch != b.Epoch || a.Beat != b.Beat || a.Json != b.Json || a.Samples.Length != b.Samples.Length) return false;
        for (int i = 0; i < a.Samples.Length; i++)
        {
            var x = a.Samples[i]; var y = b.Samples[i];
            if (x == null != (y == null)) return false;
            if (x != null && (!ReferenceEquals(x.Data, y!.Data) && x.Data != y.Data || x.RootNote != y.RootNote || x.FineTuneCents != y.FineTuneCents ||
                              x.LoopStart != y.LoopStart || x.LoopEnd != y.LoopEnd || x.Rate != y.Rate || x.Name != y.Name)) return false;
        }
        return true;
    }

    /// <summary>
    /// Make everything that changed in the song since the last call one undo step. Safe to call when nothing changed.
    /// Changes with the same <paramref name="mergeKey"/> in quick succession (a gauge being dragged) are one step.
    /// </summary>
    public void Commit(string label, string? mergeKey = null, bool load = false)
    {
        if (_restoring) return;
        int epoch = load ? ++_epochCounter : _present?.Epoch ?? _epochCounter;
        var now = Snapshot(epoch);
        if (now == null) return;
        if (_present == null) { _present = now; UpdateUndoUi(); return; }
        if (!load && Same(now, _present)) return;
        if (_toolLabel != null) { label = "Claude: " + _toolLabel; mergeKey = null; }
        else if (load && Scripts.IsRunning) label = "script run";
        _history.Push(_present, label, mergeKey);
        _present = now;
        UpdateUndoUi();
        if (!load) RefreshLiveAudio();
    }

    /// <summary>Run an MCP tool so that whatever it changes becomes one undo step named after the tool.</summary>
    public object? RunTool(string name, Func<object?> run)
    {
        _toolLabel = name.Replace('_', ' ');
        try
        {
            var result = run();
            Commit(name);
            return result;
        }
        finally { _toolLabel = null; }
    }

    public bool Undo() => Step(true);
    public bool Redo() => Step(false);

    bool Step(bool undo)
    {
        Roll.CancelDrag();
        if (_present == null) return false;
        Commit("edit"); // anything that slipped past a commit becomes its own step first
        SongSnapshot state; string label;
        bool ok = undo ? _history.TryUndo(_present, out state, out label) : _history.TryRedo(_present, out state, out label);
        if (!ok) { ShowStatus(undo ? "NOTHING TO UNDO" : "NOTHING TO REDO"); return false; }
        var from = _present;
        var keep = Roll.SelectedNotes().Select(n => (n.Step, n.Pitch, n.Length)).ToHashSet();
        _restoring = true;
        try
        {
            var song = ProjectIO.FromJson(state.Json);
            for (int i = 0; i < song.Instruments.Count && i < state.Samples.Length; i++)
                if (state.Samples[i] is { } s) song.Instruments[i].Sample = CopySample(s);
            // within one song the script editor keeps its own (text) undo: never roll the script text back with the notes
            bool sameSong = state.Epoch == from.Epoch;
            if (sameSong) song.Script = Song.Script;
            else StopPlayback();
            int channel = _selectedChannel;
            Song = song;
            Console = Consoles.Get(song.ConsoleId);
            ProjectPath = state.Path;
            _starterBeat = state.Beat;
            _dirty = true;
            _handEdited = true;
            _selectedChannel = Math.Clamp(channel, 0, Math.Max(0, song.Channels.Count - 1));
            RefreshAll();
            if (!sameSong) SyncScriptBox();
            else if (keep.Count > 0) Roll.Select(Song.Channels[_selectedChannel].Notes.Where(n => keep.Contains((n.Step, n.Pitch, n.Length))));
        }
        catch (Exception ex)
        {
            ShowStatus((undo ? "UNDO" : "REDO") + " FAILED: " + ex.Message, true);
            return false;
        }
        finally { _restoring = false; }
        _present = Snapshot(state.Epoch) ?? state;
        UpdateGuide();
        RefreshLiveAudio();
        UpdateUndoUi();
        ShowStatus((undo ? "UNDO: " : "REDO: ") + label.ToUpperInvariant());
        return true;
    }

    void UpdateUndoUi()
    {
        UndoButton.IsEnabled = _history.CanUndo;
        RedoButton.IsEnabled = _history.CanRedo;
        UndoButton.Opacity = _history.CanUndo ? 1 : 0.45;
        RedoButton.Opacity = _history.CanRedo ? 1 : 0.45;
        UndoButton.ToolTip = _history.CanUndo ? $"Undo: {_history.UndoLabel}  (Ctrl+Z) - {_history.UndoCount} step{(_history.UndoCount == 1 ? "" : "s")} kept" : "Nothing to undo (Ctrl+Z)";
        RedoButton.ToolTip = _history.CanRedo ? $"Redo: {_history.RedoLabel}  (Ctrl+Y)" : "Nothing to redo (Ctrl+Y)";
    }

    void Undo_Click(object sender, RoutedEventArgs e) => Undo();
    void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    // ------------------------------------------------------------------ command registry

    /// <summary>One editor command: shown in the F1 overlay under its group, run by its shortcuts.</summary>
    public sealed record EditorCommand(string Id, string Group, string Name, string Keys, Action Run, bool Global = false);

    readonly List<EditorCommand> _commands = new();
    readonly Dictionary<(Key, ModifierKeys), EditorCommand> _keys = new();

    /// <summary>
    /// Register a command. <paramref name="keys"/> is what the overlay shows ("Ctrl+D"); <paramref name="gestures"/> are
    /// the key combinations that run it. Global commands also work outside the piano roll (but never while typing).
    /// </summary>
    public EditorCommand RegisterCommand(string id, string group, string name, string keys, Action run, bool global = false, params (Key key, ModifierKeys mods)[] gestures)
    {
        var cmd = new EditorCommand(id, group, name, keys, run, global);
        _commands.Add(cmd);
        foreach (var g in gestures) _keys[g] = cmd;
        return cmd;
    }

    const ModifierKeys None = ModifierKeys.None, Ctrl = ModifierKeys.Control, Shift = ModifierKeys.Shift;

    void RegisterCommands()
    {
        RegisterCommand("play", "TRANSPORT", "Play / stop (from the marker, or the loop range)", "Space", TogglePlay, true, (Key.Space, None));
        RegisterCommand("play.start", "TRANSPORT", "Play from the start of the song", "Shift+Space", () => { StopPlayback(); Try(() => StartPlayback(0)); }, true, (Key.Space, Shift));
        RegisterCommand("go.start", "TRANSPORT", "Marker back to the start", "Home", () => SetMarker(0, true), false, (Key.Home, None));
        RegisterCommand("go.end", "TRANSPORT", "Marker to the end of the song", "End", () => SetMarker(Song.LengthSteps - 1, true), false, (Key.End, None));
        RegisterCommand("loop.selection", "TRANSPORT", "Loop the selected notes (drag on the ruler for any range)", "L", LoopSelection, false, (Key.L, None));
        RegisterCommand("loop.clear", "TRANSPORT", "Clear the loop range (or right-click the ruler)", "Shift+L", ClearLoop, false, (Key.L, Shift));

        RegisterCommand("undo", "EDIT", "Undo (also takes back what Claude or a script did)", "Ctrl+Z", () => Undo(), true, (Key.Z, Ctrl));
        RegisterCommand("redo", "EDIT", "Redo (also Ctrl+Shift+Z)", "Ctrl+Y", () => Redo(), true, (Key.Y, Ctrl), (Key.Z, Ctrl | Shift));
        RegisterCommand("select.all", "EDIT", "Select all notes of the channel", "Ctrl+A", Roll.SelectAll, false, (Key.A, Ctrl));
        RegisterCommand("select.none", "EDIT", "Deselect / cancel a drag", "Esc", () => { if (Roll.IsDragging) Roll.CancelDrag(); else Roll.ClearSelection(); }, false, (Key.Escape, None));
        RegisterCommand("copy", "EDIT", "Copy", "Ctrl+C", CopySelection, false, (Key.C, Ctrl));
        RegisterCommand("cut", "EDIT", "Cut", "Ctrl+X", CutSelection, false, (Key.X, Ctrl));
        RegisterCommand("paste", "EDIT", "Paste at the marker (any channel)", "Ctrl+V", () => PasteAt(null), false, (Key.V, Ctrl));
        RegisterCommand("duplicate", "EDIT", "Duplicate the selection right after itself", "Ctrl+D", DuplicateSelection, false, (Key.D, Ctrl));
        RegisterCommand("delete", "EDIT", "Delete the selection", "Del", () => Roll.DeleteSelection(), false, (Key.Delete, None), (Key.Back, None));

        RegisterCommand("move.left", "NOTES", "Move the selection one step (no selection: move the marker)", "← →", () => Nudge(-1, 0), false, (Key.Left, None));
        RegisterCommand("move.right", "NOTES", "", "", () => Nudge(1, 0), false, (Key.Right, None));
        RegisterCommand("move.up", "NOTES", "Move the selection one semitone", "↑ ↓", () => Nudge(0, 1), false, (Key.Up, None));
        RegisterCommand("move.down", "NOTES", "", "", () => Nudge(0, -1), false, (Key.Down, None));
        RegisterCommand("octave.up", "NOTES", "Move the selection one octave", "Shift+↑ ↓", () => Nudge(0, 12), false, (Key.Up, Shift));
        RegisterCommand("octave.down", "NOTES", "", "", () => Nudge(0, -12), false, (Key.Down, Shift));
        RegisterCommand("longer", "NOTES", "Make the selection longer / shorter", "Shift+→ ←", () => NudgeLength(1), false, (Key.Right, Shift));
        RegisterCommand("shorter", "NOTES", "", "", () => NudgeLength(-1), false, (Key.Left, Shift));
        RegisterCommand("bar.left", "NOTES", "Move the selection (or the marker) one bar", "Ctrl+← →", () => Nudge(-BarSteps, 0), false, (Key.Left, Ctrl));
        RegisterCommand("bar.right", "NOTES", "", "", () => Nudge(BarSteps, 0), false, (Key.Right, Ctrl));
        RegisterCommand("louder", "NOTES", "Selection louder / quieter (or drag in the VOL lane)", "] [", () => NudgeVolume(1), false, (Key.OemCloseBrackets, None));
        RegisterCommand("quieter", "NOTES", "", "", () => NudgeVolume(-1), false, (Key.OemOpenBrackets, None));

        RegisterCommand("tool.draw", "TOOLS", "Draw: click adds a note, dragging sets its length", "B or 1", () => SetTool(RollTool.Draw), false, (Key.B, None), (Key.D1, None), (Key.NumPad1, None));
        RegisterCommand("tool.select", "TOOLS", "Select: drag a box around notes (Shift adds)", "V or 2", () => SetTool(RollTool.Select), false, (Key.V, None), (Key.D2, None), (Key.NumPad2, None));
        RegisterCommand("tool.erase", "TOOLS", "Erase: click or drag over notes", "E or 3", () => SetTool(RollTool.Erase), false, (Key.E, None), (Key.D3, None), (Key.NumPad3, None));

        RegisterCommand("zoom.in", "VIEW", "Zoom in / out (also Ctrl+mouse wheel; Ctrl+Shift+wheel = row height)", "Ctrl +  /  Ctrl -", () => ZoomBy(1.25, 1), false, (Key.OemPlus, Ctrl), (Key.Add, Ctrl));
        RegisterCommand("zoom.out", "VIEW", "", "", () => ZoomBy(0.8, 1), false, (Key.OemMinus, Ctrl), (Key.Subtract, Ctrl));
        RegisterCommand("zoom.fit", "VIEW", "Fit the whole song in the window", "F", ZoomFit, false, (Key.F, None));
        RegisterCommand("zoom.reset", "VIEW", "Normal zoom", "Ctrl+0", () => ZoomTo(PianoRoll.DefaultStepW, PianoRoll.DefaultRowH), false, (Key.D0, Ctrl), (Key.NumPad0, Ctrl));
        RegisterCommand("ghost", "VIEW", "Show / hide the other channels' notes", "G", ToggleGhost, false, (Key.G, None));
        RegisterCommand("hear", "VIEW", "Hear notes while editing on / off", "H", ToggleHear, false, (Key.H, None));
        RegisterCommand("help", "VIEW", "This list", "F1", ToggleHelp, true, (Key.F1, None));
    }

    int BarSteps => Math.Max(1, Song.StepsPerBeat) * 4;

    /// <summary>Run a registered command by id (context menu, tests).</summary>
    public bool RunCommand(string id)
    {
        var cmd = _commands.FirstOrDefault(c => c.Id == id);
        if (cmd == null) return false;
        cmd.Run();
        return true;
    }

    static bool IsTyping(IInputElement? focus) => focus is TextBoxBase or PasswordBox;
    static bool OwnsKeys(IInputElement? focus) => focus is ComboBox or ComboBoxItem or Slider or ListBox or ListBoxItem or MenuItem or System.Windows.Controls.ContextMenu;

    void EditorKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers & (Ctrl | Shift | ModifierKeys.Alt);
        var focus = Keyboard.FocusedElement;
        if (IsTyping(focus) && key != Key.F1) return;
        // Esc always closes an open panel first (mixer, FX, mix analysis, shortcut list)
        if (key == Key.Escape && mods == None && Overlay.Visibility == Visibility.Visible) { CloseOverlay(); e.Handled = true; return; }
        if (!_keys.TryGetValue((key, mods), out var cmd)) return;
        if (!cmd.Global)
        {
            if (_scriptVisible || OwnsKeys(focus) || Overlay.Visibility == Visibility.Visible && key != Key.Escape) return;
            // step record owns the cursor keys while nothing is selected
            if (_recording && Roll.Selection.Count == 0 && key is Key.Left or Key.Right or Key.Home or Key.Back && mods == None) return;
        }
        else if (OwnsKeys(focus) && key == Key.Space) return;
        cmd.Run();
        e.Handled = true;
    }

    // ------------------------------------------------------------------ set-up

    readonly List<Note> _clip = new();
    bool _hear = true;

    void InitEditor()
    {
        RegisterCommands();
        Roll.Edited += label =>
        {
            _dirty = true; _handEdited = true;
            UpdateTitle(); UpdateCounts(); UpdateGuide();
            if (LengthBox.Text != Song.LengthSteps.ToString()) { bool was = _updating; _updating = true; LengthBox.Text = Song.LengthSteps.ToString(); _updating = was; Playhead.Height = Roll.Height; }
            Roll.InvalidateVisual();
            VelLane.InvalidateVisual();
            string? key = _nextMergeKey;
            _nextMergeKey = null;
            Commit(label, key);
        };
        Roll.Audition += n =>
        {
            if (!_hear || _selectedChannel >= Song.Channels.Count) return;
            var ch = Song.Channels[_selectedChannel];
            if (ch.Muted) return;
            Try(() => _audio.Audition(Song, Console, _selectedChannel, n.Pitch, n.Instrument ?? ch.Instrument, Math.Clamp(n.Volume, 1, 15)));
        };
        Roll.KeyPressed += pitch =>
        {
            if (_selectedChannel >= Song.Channels.Count) return;
            Try(() => _audio.Audition(Song, Console, _selectedChannel, pitch, AuditionInstrument()));
        };
        Roll.SelectionChanged += () =>
        {
            VelLane.InvalidateVisual(); UpdateHint();
            DeleteNoteButton.Visibility = Roll.SelectedNotes().Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        Roll.HoverChanged += UpdateHint;
        Roll.TransportChanged += () => { UpdateHint(); UpdatePlayTip(); UpdateLcd(); };
        Roll.ContextRequested += ShowRollMenu;
        VelLane.Roll = Roll;
        VelLane.Edited += label => { _dirty = true; _handEdited = true; UpdateTitle(); Commit(label); };
        RollScroll.PreviewMouseWheel += RollWheel;
        RollScroll.SizeChanged += (_, _) => SyncRollView();
        PreviewKeyDown += EditorKeyDown;

        ScaleRootBox.ItemsSource = new[] { "—" }.Concat(Scales.Roots).ToArray();
        ScaleModeBox.ItemsSource = new[] { "Major", "Minor", "Penta maj", "Penta min", "Blues", "Dorian", "Mixolydian", "Harm minor" };
        ScaleRootBox.SelectedIndex = 0;
        ScaleModeBox.SelectedIndex = 0;
        SetTool(RollTool.Draw);
        UpdateToggles();
        UpdateUndoUi();
        UpdatePlayTip();
        UpdateHint();
    }

    /// <summary>Everything editor-related that depends on the song (called at the end of RefreshAll).</summary>
    void RefreshEditor()
    {
        Roll.Marker = Math.Clamp(Roll.Marker, 0, Math.Max(0, Song.LengthSteps - 1));
        if (Roll.LoopTo > Song.LengthSteps) { Roll.LoopFrom = Roll.LoopTo = 0; }
        UpdateDurations();
        AutoStrip.StepW = Roll.StepW;
        SyncRollView();
        UpdateHint();
        UpdatePlayTip();
    }

    /// <summary>Tell the roll and the lanes which part is visible (they only draw that).</summary>
    void SyncRollView()
    {
        Roll.View = new Rect(RollScroll.HorizontalOffset, RollScroll.VerticalOffset, Math.Max(0, RollScroll.ViewportWidth), Math.Max(0, RollScroll.ViewportHeight));
        Roll.InvalidateVisual();
        Drums.View = Roll.View;
        if (DrumsVisible) Drums.InvalidateVisual();
        VelLane.Offset = RollScroll.HorizontalOffset;
        VelLane.InvalidateVisual();
        AutoStrip.Offset = RollScroll.HorizontalOffset;
        if (AutoStrip.Visibility == Visibility.Visible) AutoStrip.InvalidateVisual();
    }

    // ------------------------------------------------------------------ tools and toggles

    void SetTool(RollTool tool)
    {
        Roll.Tool = tool;
        foreach (var (b, t) in new[] { (DrawButton, RollTool.Draw), (SelectButton, RollTool.Select), (EraseButton, RollTool.Erase) })
        {
            b.Foreground = t == tool ? Gold : Brushes.White;
            b.Opacity = t == tool ? 1 : 0.75;
        }
        UpdateHint();
    }

    void Tool_Click(object sender, RoutedEventArgs e) =>
        SetTool(ReferenceEquals(sender, SelectButton) ? RollTool.Select : ReferenceEquals(sender, EraseButton) ? RollTool.Erase : RollTool.Draw);

    void UpdateToggles()
    {
        void Mark(Button b, bool on) { b.Foreground = on ? Gold : Brushes.White; b.Opacity = on ? 1 : 0.7; }
        Mark(GhostButton, Roll.ShowGhosts);
        Mark(HearButton, _hear);
        Mark(VelButton, _velWanted);
    }

    void ToggleGhost() { Roll.ShowGhosts = !Roll.ShowGhosts; Roll.InvalidateVisual(); UpdateToggles(); }
    void ToggleHear() { _hear = !_hear; UpdateToggles(); ShowStatus(_hear ? "HEAR NOTES WHILE EDITING: ON" : "HEAR NOTES WHILE EDITING: OFF"); }
    void Ghost_Click(object sender, RoutedEventArgs e) => ToggleGhost();
    void Hear_Click(object sender, RoutedEventArgs e) => ToggleHear();

    void Vel_Click(object sender, RoutedEventArgs e)
    {
        _velWanted = !_velWanted;
        VelLane.Visibility = _velWanted && !DrumsVisible ? Visibility.Visible : Visibility.Collapsed;
        UpdateToggles();
    }

    void Scale_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ScaleRootBox == null || ScaleModeBox == null || Roll == null) return;
        int root = ScaleRootBox.SelectedIndex - 1;
        Roll.ScaleMask = root < 0 ? null : Scales.Mask(root, Math.Max(0, ScaleModeBox.SelectedIndex));
        Roll.ScaleRootPitchClass = Math.Max(0, root);
        ScaleModeBox.IsEnabled = root >= 0;
        if (root < 0) Roll.FoldScale = false;
        UpdateScaleLockUi();
        UpdatePitchRows();
    }

    // ------------------------------------------------------------------ zoom

    void ZoomIn_Click(object sender, RoutedEventArgs e) => ZoomBy(1.25, 1);
    void ZoomOut_Click(object sender, RoutedEventArgs e) => ZoomBy(0.8, 1);
    void ZoomFit_Click(object sender, RoutedEventArgs e) => ZoomFit();

    void ZoomBy(double fx, double fy, Point? anchor = null) => ZoomTo(Roll.StepW * fx, fy == 1 ? Roll.RowH : Roll.RowH + (fy > 1 ? 2 : -2), anchor);

    /// <summary>Set the zoom, keeping the point under <paramref name="anchor"/> (viewport coordinates; default: the middle) in place.</summary>
    public void ZoomTo(double stepW, double rowH, Point? anchor = null)
    {
        double ax = anchor?.X ?? RollScroll.ViewportWidth / 2, ay = anchor?.Y ?? RollScroll.ViewportHeight / 2;
        ax = Math.Max(ax, PianoRoll.Gutter); ay = Math.Max(ay, PianoRoll.RulerH);
        double step = (RollScroll.HorizontalOffset + ax - PianoRoll.Gutter) / Roll.StepW;
        double row = (RollScroll.VerticalOffset + ay - PianoRoll.RulerH) / Roll.RowH;
        Roll.SetZoom(stepW, rowH);
        Drums.Refresh();
        Playhead.Height = DrumsVisible ? Drums.Height : Roll.Height;
        AutoStrip.StepW = Roll.StepW;
        RollScroll.UpdateLayout();
        RollScroll.ScrollToHorizontalOffset(Math.Max(0, step * Roll.StepW + PianoRoll.Gutter - ax));
        RollScroll.ScrollToVerticalOffset(Math.Max(0, row * Roll.RowH + PianoRoll.RulerH - ay));
        RollScroll.UpdateLayout();
        SyncRollView();
        ShowStatus(string.Create(CultureInfo.InvariantCulture, $"ZOOM {Roll.StepW / PianoRoll.DefaultStepW * 100:0} %"));
    }

    void ZoomFit()
    {
        double room = RollScroll.ViewportWidth - PianoRoll.Gutter - 44;
        if (room <= 0) return;
        ZoomTo(room / Math.Max(1, Song.LengthSteps), Roll.RowH);
        RollScroll.ScrollToHorizontalOffset(0);
    }

    void RollWheel(object sender, MouseWheelEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        if ((mods & Ctrl) != 0)
        {
            var at = e.GetPosition(RollScroll);
            if ((mods & Shift) != 0) ZoomBy(1, e.Delta > 0 ? 1.2 : 0.8, at);
            else ZoomBy(e.Delta > 0 ? 1.25 : 0.8, 1, at);
            e.Handled = true;
        }
        else if ((mods & Shift) != 0)
        {
            RollScroll.ScrollToHorizontalOffset(RollScroll.HorizontalOffset - e.Delta);
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------ clipboard and selection commands

    void CopySelection()
    {
        var sel = Roll.SelectedNotes();
        if (sel.Count == 0) { ShowStatus("NOTHING SELECTED"); return; }
        _clip.Clear();
        _clip.AddRange(NoteEdit.Clone(sel));
        ShowStatus($"COPIED {sel.Count} NOTE{(sel.Count == 1 ? "" : "S")}");
    }

    void CutSelection()
    {
        var sel = Roll.SelectedNotes();
        if (sel.Count == 0) { ShowStatus("NOTHING SELECTED"); return; }
        _clip.Clear();
        _clip.AddRange(NoteEdit.Clone(sel));
        Roll.DeleteSelection("cut");
        ShowStatus($"CUT {sel.Count} NOTE{(sel.Count == 1 ? "" : "S")}");
    }

    /// <summary>Paste the clipboard on the selected channel: at <paramref name="step"/>, else the record cursor / the marker.</summary>
    public EditReport? PasteAt(int? step)
    {
        if (_clip.Count == 0) { ShowStatus("THE CLIPBOARD IS EMPTY"); return null; }
        int at = step ?? (_recording ? Roll.CursorStep : Roll.Marker);
        var report = Roll.Paste(_clip, at, SongValidator.MaxSteps);
        if (report == null) return null;
        ReportPlaced("PASTED", report);
        if (step == null && report.Placed > 0)
        {
            // move on, so pressing Ctrl+V again continues the pattern
            int next = at + (_clip.Max(n => n.End) - _clip.Min(n => n.Step));
            if (_recording) MoveCursor(next); else SetMarker(next, false);
        }
        return report;
    }

    void DuplicateSelection()
    {
        var sel = Roll.SelectedNotes();
        if (sel.Count == 0) { ShowStatus("NOTHING SELECTED"); return; }
        var report = Roll.Paste(NoteEdit.Clone(sel), sel.Max(n => n.End), SongValidator.MaxSteps, "duplicate");
        if (report != null) ReportPlaced("DUPLICATED", report);
    }

    void ReportPlaced(string verb, EditReport r)
    {
        bool lossy = r.Dropped > 0 || r.Shifted > 0 || r.Trimmed > 0;
        string extra = (r.Dropped > 0 ? $" · {r.Dropped} DID NOT FIT" : "") + (r.Shifted > 0 ? $" · {r.Shifted} OCTAVE-SHIFTED" : "") + (r.Trimmed > 0 ? $" · {r.Trimmed} TRIMMED" : "");
        ShowStatus($"{verb} {r.Placed} NOTE{(r.Placed == 1 ? "" : "S")}{extra}", lossy);
        if (lossy)
            StatusText.ToolTip = (Roll.Polyphony <= 1 ? "This channel plays one note at a time: of notes that start together only the highest is kept, and overlaps are trimmed.\n" : "") +
                                 "Notes outside the channel's range are moved by octaves; notes beyond the maximum song length are dropped.";
    }

    void Nudge(int dStep, int dPitch)
    {
        if (Roll.Selection.Count > 0)
        {
            _nextMergeKey = "nudge-move";
            Roll.MoveSelection(dStep, dPitch);
            _nextMergeKey = null;
            return;
        }
        if (dStep != 0) SetMarker(Roll.Marker + dStep, true);
    }

    void NudgeLength(int delta)
    {
        _nextMergeKey = "nudge-length";
        Roll.ResizeSelection(delta);
        _nextMergeKey = null;
    }

    void NudgeVolume(int delta)
    {
        var sel = Roll.SelectedNotes();
        if (sel.Count == 0) return;
        bool changed = false;
        foreach (var n in sel)
        {
            int v = Math.Clamp(n.Volume + delta, 1, 15);
            if (v != n.Volume) { n.Volume = v; changed = true; }
        }
        if (!changed) return;
        _dirty = true; _handEdited = true; UpdateTitle();
        Roll.InvalidateVisual(); VelLane.InvalidateVisual();
        Commit("change note volume", "nudge-volume");
        ShowStatus($"VOLUME {sel[0].Volume}");
    }

    // ------------------------------------------------------------------ transport

    void SetMarker(int step, bool reveal)
    {
        Roll.Marker = Math.Clamp(step, 0, Math.Max(0, Song.LengthSteps - 1));
        Roll.InvalidateVisual();
        if (reveal)
        {
            double x = Roll.XOf(Roll.Marker), left = RollScroll.HorizontalOffset, width = RollScroll.ViewportWidth;
            if (x < left + PianoRoll.Gutter || x > left + width - 40) RollScroll.ScrollToHorizontalOffset(Math.Max(0, x - width / 3));
        }
        UpdateHint();
        UpdatePlayTip();
    }

    void LoopSelection()
    {
        var sel = Roll.SelectedNotes();
        if (sel.Count == 0) { ShowStatus("SELECT NOTES TO LOOP, OR DRAG ON THE RULER"); return; }
        Roll.LoopFrom = sel.Min(n => n.Step);
        Roll.LoopTo = Math.Min(Song.LengthSteps, sel.Max(n => n.End));
        Roll.InvalidateVisual();
        UpdateHint(); UpdatePlayTip();
        ShowStatus($"LOOP RANGE: STEPS {Roll.LoopFrom}-{Roll.LoopTo} · SPACE PLAYS IT");
    }

    void ClearLoop()
    {
        Roll.LoopFrom = Roll.LoopTo = 0;
        Roll.InvalidateVisual();
        UpdateHint(); UpdatePlayTip();
    }

    bool _rendering;

    void TogglePlay()
    {
        if (_audio.IsPlaying || _rendering) { StopPlayback(); return; }
        Try(PlayFromMarker);
    }

    bool HasValidLoop => Roll.HasLoop && Roll.LoopFrom >= 0 && Roll.LoopTo <= Song.LengthSteps;

    public (int From, int To) LoopExportRange => HasValidLoop
        ? (Roll.LoopFrom, Roll.LoopTo)
        : (Roll.Marker >= 0 && Roll.Marker < Song.LengthSteps ? Roll.Marker : 0, Song.LengthSteps);

    /// <summary>PLAY: the loop range (repeating) when one is set, else from the marker.</summary>
    void PlayFromMarker()
    {
        var (from, to) = LoopExportRange;
        if (HasValidLoop) StartPlayback(from, to, true);
        else StartPlayback(from);
    }

    void UpdatePlayTip()
    {
        UpdateLoopUi();
        PlayButton.ToolTip = Roll.HasLoop ? $"Play the loop range (steps {Roll.LoopFrom}-{Roll.LoopTo}) over and over  (Space) - right-click the ruler to clear it"
            : Roll.Marker > 0 ? $"Play from the marker (step {Roll.Marker}, bar {Roll.Marker / BarSteps + 1})  (Space) - Shift+Space plays from the start"
            : "Play from the start  (Space) - click the ruler above the notes to play from there, drag on it to loop a range";
    }

    // ------------------------------------------------------------------ hint line

    string Where(int step)
    {
        int bar = BarSteps, spb = Math.Max(1, Song.StepsPerBeat);
        return $"bar {step / bar + 1}, beat {step % bar / spb + 1}  (step {step})";
    }

    void UpdateHint()
    {
        if (HintText == null) return;
        if (DrumsVisible) { HintText.Text = DrumHint(); return; }
        var parts = new List<string>();
        if (Roll.HoverPitch >= 0 && Roll.HoverStep >= 0) parts.Add($"{Music.NoteName(Roll.HoverPitch)} · {Where(Roll.HoverStep)}");
        else if (Roll.HoverStep >= 0) parts.Add(Where(Roll.HoverStep));
        else if (Roll.HoverPitch >= 0) parts.Add(Music.NoteName(Roll.HoverPitch));
        int sel = Roll.Selection.Count;
        if (sel > 0) parts.Add($"{sel} selected");
        if (Roll.HasLoop) parts.Add($"loop {Roll.LoopFrom}-{Roll.LoopTo}");

        string tip = Roll.HoverZone switch
        {
            "ruler" => "Click: play from here · drag: loop a range · right-click: clear the loop",
            "keys" => "Click a key to hear it (with the instrument picked on the right)",
            "edge" => "Drag: change the length (of the whole selection)",
            "note" => Roll.Tool == RollTool.Erase ? "Click or drag: erase" : "Drag: move · Ctrl+drag: copy · Shift+click: add to selection · double-click: delete · right-click: menu",
            "empty" => Roll.Tool switch
            {
                RollTool.Select => "Drag: select notes in a box (Shift adds) · B = draw tool",
                RollTool.Erase => "Drag over notes to erase them · B = draw tool",
                _ => _recording ? "Step record: click moves the cursor; play notes on the MIDI keyboard"
                    : Roll.Polyphony <= 1 ? "Click: add a note (drag right for its length) · ONE note at a time here: a new note cuts what it overlaps · Shift+drag: select"
                    : "Click: add a note (drag right for its length) · Shift+drag: select · V = select tool",
            },
            _ => sel > 0 ? "Arrows move · Shift+←→ length · Ctrl+C/X/V/D · Del · [ ] volume · F1 = all shortcuts"
                : "Space = play · click the ruler to set the start · Ctrl+wheel = zoom · F1 = all shortcuts",
        };
        HintText.Text = (parts.Count > 0 ? string.Join("   ·   ", parts) + "      " : "") + tip;
    }

    // ------------------------------------------------------------------ context menu

    void ShowRollMenu(Point at, Note? note)
    {
        var menu = new ContextMenu { PlacementTarget = Roll, Placement = PlacementMode.MousePoint };
        void Item(string header, string gesture, Action run, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, InputGestureText = gesture, IsEnabled = enabled };
            mi.Click += (_, _) => run();
            menu.Items.Add(mi);
        }
        int count = Roll.Selection.Count, clickStep = Roll.LastClickStep;
        bool any = count > 0;
        Item("Cut", "Ctrl+X", CutSelection, any);
        Item("Copy", "Ctrl+C", CopySelection, any);
        Item($"Paste here ({Where(clickStep)})", "", () => PasteAt(clickStep), _clip.Count > 0);
        Item("Duplicate", "Ctrl+D", DuplicateSelection, any);
        Item("Delete", "Del", () => Roll.DeleteSelection(), any);
        menu.Items.Add(new Separator());
        Item("Select all", "Ctrl+A", Roll.SelectAll);
        Item("Loop the selection", "L", LoopSelection, any);
        Item("Play from here", "", () => { SetMarker(clickStep, false); StopPlayback(); Try(PlayFromMarker); });
        if (any)
        {
            menu.Items.Add(new Separator());
            var vol = new MenuItem { Header = "Volume" };
            foreach (int v in new[] { 15, 12, 9, 6, 3 })
            {
                int value = v;
                var mi = new MenuItem { Header = value == 15 ? "15 (full)" : value.ToString() };
                mi.Click += (_, _) => Roll.SetSelectionVolume(value);
                vol.Items.Add(mi);
            }
            menu.Items.Add(vol);
            var chIns = Song.FindInstrument(Song.Channels[_selectedChannel].Instrument);
            Item($"Use the channel's instrument ({chIns?.Name ?? "?"})", "", () => Roll.SetSelectionInstrument(null), Roll.SelectedNotes().Any(n => n.Instrument != null));
            if (SelectedInstrument is { } pick)
                Item($"Use the instrument picked in the list ({pick.Name})", "", () => Roll.SetSelectionInstrument(pick.Id));
        }
        menu.IsOpen = true;
    }

    // ------------------------------------------------------------------ shortcut overlay

    void Help_Click(object sender, RoutedEventArgs e) => ToggleHelp();

    void ToggleHelp()
    {
        if (_overlayKind == "help") { CloseOverlay(); return; }
        var columns = new WrapPanel { Orientation = Orientation.Horizontal, MaxWidth = Math.Max(520, ActualWidth - 90) };
        StackPanel? column = null;
        int rows = 0;
        foreach (var group in _commands.GroupBy(c => c.Group))
        {
            var visible = group.Where(c => c.Name.Length > 0).ToList();
            if (column == null || rows + visible.Count > 17) { column = new StackPanel { Margin = new Thickness(0, 0, 26, 12) }; columns.Children.Add(column); rows = 0; }
            column.Children.Add(new PixelText { Text = group.Key, Foreground = Gold, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, rows == 0 ? 0 : 10, 0, 5) });
            rows += 2;
            foreach (var c in visible)
            {
                var line = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                var keys = new TextBlock { Text = c.Keys, Width = 116, Foreground = Sky, FontWeight = FontWeights.Bold, FontSize = 12, TextWrapping = TextWrapping.Wrap };
                var name = new TextBlock { Text = c.Name, Foreground = Soft, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 262 };
                line.Children.Add(keys);
                line.Children.Add(name);
                column.Children.Add(line);
                rows++;
            }
        }
        var mouse = new StackPanel { Margin = new Thickness(0, 0, 0, 0) };
        mouse.Children.Add(new PixelText { Text = "MOUSE", Foreground = Gold, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 5) });
        foreach (var (k, t) in new[]
                 {
                     ("Click empty", "Add a note (DRAW tool); drag right to set its length"),
                     ("Drag a note", "Move it - with the whole selection"),
                     ("Drag right edge", "Change the length"),
                     ("Ctrl+drag", "Copy the selection"),
                     ("Shift+click", "Add / remove a note from the selection"),
                     ("Shift+drag", "Select notes in a box (any tool)"),
                     ("Double-click", "Delete the note"),
                     ("Right-click", "Menu: cut, copy, paste here, volume, instrument"),
                     ("Ruler click / drag", "Play from here / loop a range"),
                     ("Keyboard column", "Hear a key"),
                     ("VOL lane drag", "Set note volumes (selection moves together)"),
                     ("Wheel", "Scroll · Shift = sideways · Ctrl = zoom · Ctrl+Shift = row height"),
                     ("Drum grid cell", "Click: hit on / off · drag: paint · right-click: clear"),
                     ("Shift / Ctrl+click", "Drum grid: cycle ghost / normal / accent · write an accent"),
                     ("Drum row name", "Click: hear it · box in front: mute the row while playing"),
                     ("Channel name", "Double-click: rename · S / M buttons: solo / mute"),
                     ("Panel edges", "Drag to resize the side panels (F2 / F3 hide them)"),
                 })
        {
            var line = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
            line.Children.Add(new TextBlock { Text = k, Width = 116, Foreground = Sky, FontWeight = FontWeights.Bold, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            line.Children.Add(new TextBlock { Text = t, Foreground = Soft, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 262 });
            mouse.Children.Add(line);
        }
        columns.Children.Add(mouse);
        ShowOverlay("help", "♪ SHORTCUTS", columns);
    }

    // ------------------------------------------------------------------ test hook (debug_editor MCP tool)

    static JsonObject NoteNode(Note n) => new() { ["step"] = n.Step, ["length"] = n.Length, ["pitch"] = n.Pitch, ["note"] = Music.NoteName(n.Pitch), ["volume"] = n.Volume };

    /// <summary>Drive the editor the way keyboard / menu / toolbar input does, and report its state (tests).</summary>
    public JsonObject EditorDebug(JsonObject a)
    {
        string action = a["action"]?.GetValue<string>() ?? "state";
        int I(string k, int def = 0) => a[k] is JsonValue v && v.TryGetValue(out double d) ? (int)d : def;
        double D(string k, double def) => a[k] is JsonValue v && v.TryGetValue(out double d) ? d : def;
        var ch = Song.Channels[_selectedChannel];
        var result = new JsonObject();
        switch (action)
        {
            case "state": break;
            case "channel": SelectChannel(I("index")); break;
            case "select":
                if (a["all"]?.GetValue<bool>() == true) Roll.SelectAll();
                else if (a["none"]?.GetValue<bool>() == true) Roll.ClearSelection();
                else Roll.Select(NoteEdit.InRect(Song.Channels[_selectedChannel], I("fromStep"), I("toStep", int.MaxValue - 1), I("minPitch"), I("maxPitch", 127)), a["add"]?.GetValue<bool>() == true);
                break;
            case "add": Roll.InsertNote(new Note { Step = I("step"), Pitch = I("pitch", 60), Length = I("length", Roll.DefaultLength), Volume = I("volume", 15) }); break;
            case "move": result["done"] = Roll.MoveSelection(I("dStep"), I("dPitch")); break;
            case "resize": result["done"] = Roll.ResizeSelection(I("delta")); break;
            case "volume": result["done"] = Roll.SetSelectionVolume(I("value", 15)); break;
            case "paste": result["report"] = PasteAt(a["step"] == null ? null : I("step"))?.ToString(); break;
            case "marker": SetMarker(I("step"), true); break;
            case "loop": Roll.LoopFrom = I("from"); Roll.LoopTo = I("to"); Roll.InvalidateVisual(); UpdatePlayTip(); break;
            case "zoom": ZoomTo(D("stepW", Roll.StepW), D("rowH", Roll.RowH)); break;
            case "scroll": RollScroll.ScrollToHorizontalOffset(D("x", RollScroll.HorizontalOffset)); RollScroll.ScrollToVerticalOffset(D("y", RollScroll.VerticalOffset)); RollScroll.UpdateLayout(); SyncRollView(); break;
            case "scale": ScaleRootBox.SelectedIndex = I("root", -1) + 1; ScaleModeBox.SelectedIndex = I("mode"); break;
            case "view": if (a["name"]?.GetValue<string>() == "script") ShowView(true); else { SetNoteView(a["name"]?.GetValue<string>() ?? "roll"); ShowView(false); } break;
            case "kit": KitBox.SelectedIndex = Math.Max(0, Array.IndexOf(DrumGridModel.Kits, a["name"]?.GetValue<string>() ?? "default")); break;
            case "solo": ToggleSolo(I("index")); break;
            case "panel": TogglePanel(a["side"]?.GetValue<string>() != "right"); break;
            case "mixer": ToggleMixer(); break;
            case "instrument": SelectInstrument(I("id")); break;
            case "search": InstrumentSearch.Text = a["text"]?.GetValue<string>() ?? ""; break;
            case "command":
                result["done"] = RunCommand(a["id"]?.GetValue<string>() ?? "");
                break;
            case "key":
            {
                // look a key combination up exactly as EditorKeyDown does ("Ctrl+Shift+Z")
                string text = a["key"]?.GetValue<string>() ?? "";
                var mods = None;
                var parts = text.Split('+');
                foreach (string p in parts[..^1])
                    mods |= p.Trim().ToLowerInvariant() switch { "ctrl" => Ctrl, "shift" => Shift, "alt" => ModifierKeys.Alt, _ => None };
                bool known = Enum.TryParse<Key>(parts[^1].Trim(), true, out var key) && _keys.TryGetValue((key, mods), out var cmd);
                result["command"] = known ? _keys[(key, mods)].Id : null;
                if (known) _keys[(key, mods)].Run();
                break;
            }
            case "render":
            {
                // time a forced re-render of the visible part of the roll
                var sw = System.Diagnostics.Stopwatch.StartNew();
                int n = Math.Max(1, I("count", 20));
                for (int i = 0; i < n; i++) { Roll.InvalidateVisual(); Roll.UpdateLayout(); Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render); }
                result["msPerRender"] = Math.Round(sw.Elapsed.TotalMilliseconds / n, 2);
                break;
            }
            default: throw new ArgumentException($"unknown action '{action}'");
        }
        ch = Song.Channels[_selectedChannel];
        result["channel"] = _selectedChannel;
        result["noteView"] = _scriptVisible ? "script" : _noteView;
        result["drumRows"] = new JsonArray(Drums.Rows.Select(r => (JsonNode?)(r.Name + "@" + r.Pitch)).ToArray());
        result["kit"] = KitOfChannel(_selectedChannel);
        result["solo"] = new JsonArray(_solo.OrderBy(i => i).Select(i => (JsonNode?)i).ToArray());
        result["panels"] = (_leftShown ? "L" : "-") + (_rightShown ? "R" : "-") + $" {LeftCol.ActualWidth:0}/{RightCol.ActualWidth:0}";
        result["instrument"] = SelectedInstrument?.Name;
        result["listed"] = InstrumentList.Items.Count;
        result["overlay"] = _overlayKind;
        result["rowMutes"] = _rowMutes.Values.Sum(v => v.Count);
        result["playing"] = _audio.IsPlaying || _rendering;
        result["tool"] = Roll.Tool.ToString().ToLowerInvariant();
        result["notes"] = ch.Notes.Count;
        result["selection"] = new JsonArray(Roll.SelectedNotes().Take(40).Select(n => (JsonNode?)NoteNode(n)).ToArray());
        result["selected"] = Roll.Selection.Count;
        result["marker"] = Roll.Marker;
        result["loop"] = Roll.HasLoop ? new JsonArray(Roll.LoopFrom, Roll.LoopTo) : null;
        result["stepW"] = Math.Round(Roll.StepW, 2);
        result["rowH"] = Roll.RowH;
        result["lengthSteps"] = Song.LengthSteps;
        result["clipboard"] = _clip.Count;
        result["undo"] = _history.UndoLabel;
        result["redo"] = _history.RedoLabel;
        result["undoSteps"] = _history.UndoCount;
        result["status"] = StatusText.Text;
        result["hint"] = HintText.Text;
        result["view"] = string.Create(CultureInfo.InvariantCulture, $"{Roll.View.X:0},{Roll.View.Y:0} {Roll.View.Width:0}x{Roll.View.Height:0}");
        return result;
    }
}
