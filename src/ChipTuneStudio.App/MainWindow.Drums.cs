using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App;

// The DRUM GRID view (a step sequencer over the selected channel) and the switch between the note views.
// The grid's rows come from Core's DrumGridModel; what it writes are ordinary notes of the channel.
public partial class MainWindow
{
    /// <summary>"roll" or "drums": which note editor the PIANO ROLL / DRUM GRID tabs show.</summary>
    string _noteView = "roll";
    readonly Dictionary<int, string> _kits = new();
    readonly Dictionary<int, List<DrumRow>> _extraRows = new();
    readonly Dictionary<int, HashSet<(int, int)>> _rowMutes = new();

    bool DrumsVisible => !_scriptVisible && _noteView == "drums";

    void InitDrums()
    {
        Drums.Roll = Roll;
        KitBox.ItemsSource = new[] { "CLASSIC", "808", "909" };
        Drums.Edited += label =>
        {
            _dirty = true; _handEdited = true;
            UpdateTitle(); UpdateCounts(); UpdateGuide();
            Roll.InvalidateVisual();
            Commit(label);
        };
        Drums.AuditionRow += (row, volume) =>
        {
            if (!_hear && Drums.IsDragging || _selectedChannel >= Song.Channels.Count) return;
            Try(() => _audio.Audition(Song, Console, _selectedChannel, row.Pitch, row.InstrumentId, volume));
        };
        Drums.TransportChanged += () => { Roll.InvalidateVisual(); UpdateHint(); UpdatePlayTip(); };
        Drums.HoverChanged += UpdateHint;
        Drums.MuteChanged += () => { UpdateHint(); RefreshLiveAudio(); };
        Drums.RowMenuRequested += ShowDrumRowMenu;

        RegisterCommand("view.drums", "VIEW", "Switch between the piano roll and the drum grid", "D", () => SetNoteView(_noteView == "drums" ? "roll" : "drums"), false, (Key.D, None));
        RegisterCommand("drum.dupbar", "DRUM GRID", "Copy this channel's bar at the marker into the next bar", "Ctrl+B", DuplicateDrumBar, false, (Key.B, Ctrl));
        RegisterCommand("drum.clearbar", "DRUM GRID", "Clear this channel's bar at the marker", "Ctrl+Shift+B", ClearDrumBar, false, (Key.B, Ctrl | Shift));
    }

    /// <summary>Forget the per-song drum grid state (a different song was loaded).</summary>
    void ResetDrumState()
    {
        _kits.Clear(); _extraRows.Clear(); _rowMutes.Clear(); _solo.Clear();
    }

    void DrumTab_Click(object sender, RoutedEventArgs e) { SetNoteView("drums"); ShowView(false); }

    public void SetNoteView(string view)
    {
        string next = view == "drums" ? "drums" : "roll";
        if (next != _noteView)
        {
            // the two views have different heights: each keeps its own vertical scroll position
            if (_noteView == "roll") _rollScrollY = RollScroll.VerticalOffset;
            _noteView = next;
            if (next == "drums") Roll.ClearSelection();
            ApplyNoteView();
            RollScroll.ScrollToVerticalOffset(next == "drums" ? 0 : _rollScrollY);
            RollScroll.UpdateLayout();
            SyncRollView();
            return;
        }
        if (_noteView == "drums") Roll.ClearSelection();
        ApplyNoteView();
    }

    /// <summary>Show the roll or the drum grid inside the note view, with the tools that belong to it.</summary>
    void ApplyNoteView()
    {
        bool drums = _noteView == "drums";
        Roll.Visibility = drums ? Visibility.Collapsed : Visibility.Visible;
        Drums.Visibility = drums ? Visibility.Visible : Visibility.Collapsed;
        ToolGroup.Visibility = RollOptionGroup.Visibility = RollKeyGroup.Visibility = RollMidiGroup.Visibility = drums ? Visibility.Collapsed : Visibility.Visible;
        ScaleLockButton.Visibility = drums ? Visibility.Collapsed : Visibility.Visible;
        ToolsButton.Visibility = _scriptVisible ? Visibility.Collapsed : Visibility.Visible;
        DrumGroup.Visibility = drums ? Visibility.Visible : Visibility.Collapsed;
        VelLane.Visibility = drums ? Visibility.Collapsed : _velWanted ? Visibility.Visible : Visibility.Collapsed;
        if (drums) AutoStrip.Visibility = Visibility.Collapsed; else RefreshAutomationStrip();
        void Tab(Button b, bool on) { b.Foreground = on ? Gold : Brushes.White; b.Opacity = on ? 1 : 0.7; }
        Tab(RollTab, !_scriptVisible && !drums);
        Tab(DrumTab, !_scriptVisible && drums);
        Tab(ScriptTab, _scriptVisible);
        RefreshDrums();
        Playhead.Height = drums ? Drums.Height : Roll.Height;
        RollScroll.UpdateLayout();
        SyncRollView();
        UpdateToggles();
        UpdateHint();
        UpdateGuide();
    }

    bool _velWanted = true;
    double _rollScrollY;

    /// <summary>Is this a channel one would program drums on (its role or kind says so, or it already holds mostly drum hits)?</summary>
    bool IsDrumChannel(int index)
    {
        if (index < 0 || index >= Song.Channels.Count || index >= Console.ChannelCount(Song)) return false;
        var spec = Console.SpecOf(Song, index);
        if (spec.Role.StartsWith("drum", StringComparison.OrdinalIgnoreCase) || spec.Role.StartsWith("perc", StringComparison.OrdinalIgnoreCase) || spec.Kind is "noise" or "dpcm" or "adpcm") return true;
        var ch = Song.Channels[index];
        if (ch.Notes.Count == 0) return DrumGridModel.IsDrum(Song.FindInstrument(ch.Instrument));
        int drum = ch.Notes.Count(n => DrumGridModel.IsDrum(Song.FindInstrument(n.Instrument ?? ch.Instrument)));
        return drum * 2 > ch.Notes.Count;
    }

    /// <summary>The kit a channel shows: the one its drum notes use; the picked one only while it has no drum notes yet.</summary>
    string KitOfChannel(int index)
    {
        var ch = Song.Channels[index];
        bool anyDrums = ch.Notes.Any(n => DrumGridModel.IsDrum(Song.FindInstrument(n.Instrument ?? ch.Instrument)));
        return !anyDrums && _kits.TryGetValue(index, out var k) ? k : DrumGridModel.DetectKit(Song, index);
    }

    /// <summary>Rebuild the grid's rows for the selected channel (cheap; call after anything that may change them).</summary>
    void RefreshDrums()
    {
        if (Drums == null) return;
        int c = _selectedChannel;
        bool suggest = IsDrumChannel(c);
        DrumTab.Content = suggest ? "Drums ★" : "Drums";
        if (c < 0 || c >= Song.Channels.Count || c >= Console.ChannelCount(Song)) return;
        var spec = Console.SpecOf(Song, c);
        string kit = KitOfChannel(c);
        bool kits = DrumGridModel.HasKits(Song, spec);
        KitGroup.Visibility = kits ? Visibility.Visible : Visibility.Collapsed;
        bool was = _updating;
        _updating = true;
        KitBox.SelectedIndex = Math.Max(0, Array.IndexOf(DrumGridModel.Kits, kit));
        _updating = was;
        Drums.Song = Song; Drums.Console = Console; Drums.Channel = c;
        Drums.Rows = DrumGridModel.Rows(Song, Console, c, kit, _extraRows.GetValueOrDefault(c));
        if (!_rowMutes.TryGetValue(c, out var mutes)) _rowMutes[c] = mutes = new HashSet<(int, int)>();
        Drums.MutedRows = mutes;
        Drums.Refresh();
        if (DrumsVisible) Playhead.Height = Drums.Height;
    }

    void Kit_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || KitBox.SelectedIndex < 0 || Drums == null) return;
        string kit = DrumGridModel.Kits[KitBox.SelectedIndex];
        int c = _selectedChannel;
        _kits[c] = kit;
        int moved = DrumGridModel.SwapKit(Song, Console, c, kit);
        if (moved > 0)
        {
            SongEdited($"switch drum kit to {KitBox.SelectedItem}");
            ShowStatus($"KIT {KitBox.SelectedItem}: {moved} HIT{(moved == 1 ? "" : "S")} MOVED TO ITS DRUMS");
        }
        else RefreshDrums();
    }

    void DrumAddRow_Click(object sender, RoutedEventArgs e)
    {
        int c = _selectedChannel;
        if (c >= Console.ChannelCount(Song)) return;
        var spec = Console.SpecOf(Song, c);
        var have = Drums.Rows.Select(r => r.InstrumentId).ToHashSet();
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };
        void Add(ItemsControl parent, Instrument ins)
        {
            var mi = new MenuItem { Header = ins.Name };
            mi.Click += (_, _) =>
            {
                if (!_extraRows.TryGetValue(c, out var list)) _extraRows[c] = list = new List<DrumRow>();
                list.Add(DrumGridModel.RowFor(ins, spec, true));
                RefreshDrums();
                ShowStatus("ROW ADDED: " + ins.Name.ToUpperInvariant());
            };
            parent.Items.Add(mi);
        }
        var usable = Song.Instruments.Where(i => Midi.KindOk(i.For, spec.Kind) && !have.Contains(i.Id)).ToList();
        var drumIns = usable.Where(DrumGridModel.IsDrum).ToList();
        foreach (var group in drumIns.GroupBy(DrumGridModel.KitOf))
        {
            if (drumIns.Count <= 14) { foreach (var i in group) Add(menu, i); continue; }
            var sub = new MenuItem { Header = group.Key == "default" ? "Classic drums" : group.Key + " kit" };
            foreach (var i in group) Add(sub, i);
            menu.Items.Add(sub);
        }
        var melodic = usable.Where(i => !DrumGridModel.IsDrum(i)).ToList();
        if (melodic.Count > 0)
        {
            var sub = new MenuItem { Header = "Any other instrument" };
            foreach (var i in melodic.Take(160)) Add(sub, i);
            menu.Items.Add(sub);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "Every instrument this channel can play already has a row", IsEnabled = false });
        menu.IsOpen = true;
    }

    void ShowDrumRowMenu(DrumRow row)
    {
        var ch = Song.Channels[_selectedChannel];
        var menu = new ContextMenu { PlacementTarget = Drums, Placement = PlacementMode.MousePoint };
        void Item(string header, Action run, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled };
            mi.Click += (_, _) => run();
            menu.Items.Add(mi);
        }
        int hits = ch.Notes.Count(n => DrumGridModel.Matches(ch, row, n));
        var key = (row.InstrumentId, row.Pitch);
        Item("Hear " + row.Name, () => Try(() => _audio.Audition(Song, Console, _selectedChannel, row.Pitch, row.InstrumentId, DrumGrid.Normal)));
        Item(Drums.MutedRows.Contains(key) ? "Unmute this row" : "Mute this row (playback only)", () => { if (!Drums.MutedRows.Remove(key)) Drums.MutedRows.Add(key); Drums.InvalidateVisual(); RefreshLiveAudio(); });
        Item($"Clear the row ({hits} hit{(hits == 1 ? "" : "s")})", () => { DrumGridModel.ClearRow(ch, row); SongEdited("clear drum row " + row.Name); }, hits > 0);
        Item("Fill every beat", () => FillRow(row, Math.Max(1, Song.StepsPerBeat)));
        Item("Fill every half beat", () => FillRow(row, Math.Max(1, Song.StepsPerBeat / 2)), Song.StepsPerBeat >= 2);
        Item("Show the instrument on the right", () => SelectInstrument(row.InstrumentId));
        if (row.Extra)
            Item("Remove the row", () => { _extraRows.GetValueOrDefault(_selectedChannel)?.RemoveAll(r => r.InstrumentId == row.InstrumentId && r.Pitch == row.Pitch); RefreshDrums(); }, hits == 0);
        menu.IsOpen = true;
    }

    /// <summary>Write a hit of the row every <paramref name="every"/> steps of the loop range (or the marker's bar).</summary>
    void FillRow(DrumRow row, int every)
    {
        var (from, to) = BarRange();
        var ch = Song.Channels[_selectedChannel];
        bool any = false;
        for (int s = from; s < to; s += every) any |= DrumGridModel.Set(ch, row, s, DrumGrid.Normal, Drums.Polyphony);
        if (any) SongEdited("fill drum row " + row.Name);
    }

    void DrumDupBar_Click(object sender, RoutedEventArgs e) => DuplicateDrumBar();
    void DrumClearBar_Click(object sender, RoutedEventArgs e) => ClearDrumBar();

    /// <summary>Copy the selected channel's notes of the marker's bar into the next bar and move the marker there.</summary>
    void DuplicateDrumBar()
    {
        int bar = BarSteps, from = Roll.Marker / bar * bar, to = from + bar;
        var ch = Song.Channels[_selectedChannel];
        var src = NoteEdit.Clone(ch.Notes.Where(n => n.Step >= from && n.Step < to));
        if (src.Count == 0) { ShowStatus($"BAR {from / bar + 1} OF THIS CHANNEL IS EMPTY"); return; }
        if (to + bar > SongValidator.MaxSteps) { ShowStatus("THE SONG CANNOT GET ANY LONGER", true); return; }
        ch.Notes.RemoveAll(n => n.Step >= to && n.Step < to + bar);
        foreach (var n in src) { n.Step += bar; ch.Notes.Add(n); }
        ch.Notes.Sort((a, b) => a.Step != b.Step ? a.Step.CompareTo(b.Step) : a.Pitch.CompareTo(b.Pitch));
        if (to + bar > Song.LengthSteps) Song.LengthSteps = to + bar;
        Roll.Marker = to;
        SongEdited($"duplicate bar {from / bar + 1} of {ch.Name}");
        SetMarker(to, true);
        ShowStatus($"BAR {from / bar + 1} COPIED TO BAR {to / bar + 1}");
    }

    void ClearDrumBar()
    {
        int bar = BarSteps, from = Roll.Marker / bar * bar;
        var ch = Song.Channels[_selectedChannel];
        int n = ch.Notes.RemoveAll(x => x.Step >= from && x.Step < from + bar);
        if (n == 0) { ShowStatus($"BAR {from / bar + 1} OF THIS CHANNEL IS ALREADY EMPTY"); return; }
        SongEdited($"clear bar {from / bar + 1} of {ch.Name}");
        ShowStatus($"BAR {from / bar + 1}: {n} NOTE{(n == 1 ? "" : "S")} REMOVED");
    }

    string DrumHint()
    {
        var parts = new List<string>();
        if (Drums.HoverRow >= 0 && Drums.HoverRow < Drums.Rows.Count)
        {
            var row = Drums.Rows[Drums.HoverRow];
            parts.Add(Drums.HoverStep >= 0 ? $"{row.Name} · {Where(Drums.HoverStep)}" : row.Name);
        }
        else if (Drums.HoverStep >= 0) parts.Add(Where(Drums.HoverStep));
        if (Roll.HasLoop) parts.Add($"loop {Roll.LoopFrom}-{Roll.LoopTo}");
        string tip = Drums.HoverZone switch
        {
            "ruler" => "Click: play from here · drag: loop a range · right-click: clear the loop",
            "mute" => "Click: mute this row while playing (the song itself is not changed)",
            "name" => "Click: hear the drum · right-click: clear, fill, mute, remove",
            "cell" => Drums.Polyphony <= 1
                ? "Click: on / off · drag: paint · Shift+click: accent · ONE hit per step here (dots = taken)"
                : "Click: on / off · drag: paint · Shift+click: ghost / normal / accent · right-click: clear",
            _ => Drums.Rows.Count == 0 ? "This channel has no drum sounds yet: + ROW adds one, or pick another channel"
                : "Click the cells to program a beat · Ctrl+B copies the bar to the next · Space = play · D = piano roll",
        };
        return (parts.Count > 0 ? string.Join("   ·   ", parts) + "      " : "") + tip;
    }

    /// <summary>The empty-song guide is shown while the song has no notes at all.</summary>
    void UpdateGuide()
    {
        if (GuidePanel == null) return;
        bool starter = IsStarter && Song.Channels.Count >= 5;
        bool empty = !_scriptVisible && !DrumsVisible && Song.Channels.Count > _selectedChannel &&
            (Song.Channels.All(c => c.Notes.Count == 0) || starter && _selectedChannel == 0 && Song.Channels[0].Notes.Count == 0);
        GuideText.Text = "Press Play, then click the grid to add a note. Drag right to make it longer.";
        GuidePanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        RemoveBeatButton.IsEnabled = CanRemoveBeat;
        RemoveBeatButton.Visibility = CanRemoveBeat ? Visibility.Visible : Visibility.Collapsed;
    }
}
