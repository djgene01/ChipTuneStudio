using System.Windows;
using System.Windows.Controls;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App;

public partial class MainWindow
{
    // Ordinary editable notes, not a metronome: saving and exporting include the beat.
    static Song StarterLoop(ConsoleTemplate nes)
    {
        var song = nes.CreateSong("Untitled Loop");
        song.Bpm = 120;
        song.LengthSteps = 8 * song.StepsPerBeat;
        song.Loop = true;
        var hats = song.Channels.Single(c => c.Name == "Noise");
        var kick = song.Channels.Single(c => c.Name == "DPCM");
        var snare = song.Instruments.Single(i => i.Name == "Noise Snare");
        for (int step = 0; step < song.LengthSteps; step += 4)
        {
            if (step % 8 == 0)
                kick.Notes.Add(new Note { Step = step, Pitch = 60, Length = 2, Volume = 13 });
            else
                hats.Notes.Add(new Note { Step = step, Pitch = 79, Length = 1, Volume = 9, Instrument = snare.Id });
            hats.Notes.Add(new Note { Step = step + 2, Pitch = 96, Length = 1, Volume = 6 });
        }
        return song;
    }

    sealed record NoteDuration(int Steps, int PerBeat)
    {
        public override string ToString()
        {
            int bar = 4 * PerBeat;
            string unit = Steps == 1 ? "step" : "steps";
            return bar % Steps == 0 ? $"1/{bar / Steps} · {Steps} {unit}" : $"{Steps} {unit}";
        }
    }

    void UpdateDurations()
    {
        if (NoteLenBox.SelectedItem is NoteDuration current && current.PerBeat == Song.StepsPerBeat) return;
        int selected = NoteLenBox.SelectedItem is NoteDuration duration ? duration.Steps : 2;
        var choices = new[] { 1, 2, 3, 4, 6, 8, 12, 16 }.Select(n => new NoteDuration(n, Song.StepsPerBeat)).ToArray();
        NoteLenBox.ItemsSource = choices;
        NoteLenBox.SelectedItem = choices.First(n => n.Steps == selected);
    }

    enum StarterBeat { None, Available, Removed }
    StarterBeat _starterBeat = StarterBeat.Available;
    bool IsStarter => _starterBeat != StarterBeat.None && Console.Id == Consoles.All[0].Id;
    bool CanRemoveBeat => IsStarter && _starterBeat == StarterBeat.Available && Song.Channels.Count >= 5
        && (Song.Channels[3].Notes.Count > 0 || Song.Channels[4].Notes.Count > 0);

    void NewLoop_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return;
        LoadSong(StarterLoop(Consoles.All[0]), null, false, StarterBeat.Available);
        StartMelody();
    }

    void StartMelody()
    {
        SetNoteView("roll");
        ShowView(false);
        SetTool(RollTool.Draw);
        ScaleModeBox.SelectedIndex = 0;
        ScaleRootBox.SelectedIndex = 1;
        Roll.FoldScale = true;
        UpdatePitchRows();
        FitStarter();
        UpdateGuide();
    }

    void FitStarter()
    {
        double room = RollScroll.ViewportWidth - PianoRoll.Gutter - 2;
        if (room <= 0) return;
        Roll.SetZoom(room / Song.LengthSteps, 22);
        RollScroll.ScrollToHorizontalOffset(0);
        CenterMelody();
    }

    void CenterMelody()
    {
        Playhead.Height = Roll.Height;
        int pitch = Song.Channels[_selectedChannel].Notes.FirstOrDefault()?.Pitch ?? 72;
        RollScroll.ScrollToVerticalOffset(Math.Max(0, Roll.YOf(pitch) - RollScroll.ViewportHeight / 2));
        SyncRollView();
    }

    void UpdatePitchRows()
    {
        FoldButton.IsEnabled = Roll.ScaleMask != null;
        FoldButton.Content = Roll.FoldScale ? "All notes" : "Scale only";
        Roll.Refresh();
        if (!DrumsVisible && IsLoaded) CenterMelody();
    }

    void Fold_Click(object sender, RoutedEventArgs e)
    {
        Roll.FoldScale = !Roll.FoldScale;
        Roll.ScaleLock = false;
        UpdateScaleLockUi();
        UpdatePitchRows();
    }

    void RemoveBeat_Click(object sender, RoutedEventArgs e)
    {
        if (!CanRemoveBeat) return;
        // Never clear a user's replacement pattern. Only remove unmodified starter hits.
        var template = StarterLoop(Console);
        foreach (int i in new[] { 3, 4 })
        {
            var notes = Song.Channels[i].Notes;
            foreach (var hit in template.Channels[i].Notes)
            {
                var match = notes.Find(n => n.Step == hit.Step && n.Length == hit.Length && n.Pitch == hit.Pitch
                    && n.Volume == hit.Volume && n.Instrument == hit.Instrument);
                if (match != null) notes.Remove(match);
            }
        }
        _starterBeat = StarterBeat.Removed;
        SongEdited("remove starter beat");
        UpdateGuide();
    }

    static string TrackName(Channel channel, ChannelSpec? spec)
    {
        if (spec == null || channel.Name != spec.Name) return channel.Name;
        return spec.Role switch
        {
            "lead" => "Melody", "harmony" => "Harmony", "bass" => "Bass",
            "drums" => spec.Kind == "dpcm" ? "Percussion" : "Drums",
            _ => channel.Name
        };
    }

    static ContextMenu Dropdown(object sender)
    {
        var button = (Button)sender;
        return button.ContextMenu = new ContextMenu
        {
            PlacementTarget = button,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };
    }

    static void AddAction(ContextMenu menu, string text, RoutedEventHandler handler)
    {
        var item = new MenuItem { Header = text };
        item.Click += handler;
        menu.Items.Add(item);
    }

    void FileMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = Dropdown(sender);
        AddAction(menu, "New starter loop (NES)", NewLoop_Click);
        AddAction(menu, "New blank song", New_Click);
        AddAction(menu, "Load example", Example_Click);
        AddAction(menu, "Open or import…", Open_Click);
        menu.Items.Add(new Separator());
        AddAction(menu, "Save", Save_Click);
        AddAction(menu, "Save as…", SaveAs_Click);
        menu.IsOpen = true;
    }

    void Advanced_Click(object sender, RoutedEventArgs e)
    {
        bool show = AdvancedPanel.Visibility != Visibility.Visible;
        AdvancedPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        AdvancedButton.Foreground = show ? Gold : System.Windows.Media.Brushes.White;
    }

    void Tools_Click(object sender, RoutedEventArgs e)
    {
        bool show = ExtraTools.Visibility != Visibility.Visible;
        ExtraTools.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ToolsButton.Content = show ? "Tools ▴" : "Tools ▾";
    }

    void DeleteNote_Click(object sender, RoutedEventArgs e) => Roll.DeleteSelection();

    void LoopLength_Click(object sender, RoutedEventArgs e)
    {
        var menu = Dropdown(sender);
        foreach (int bars in new[] { 1, 2, 4, 8, 16, 32 })
        {
            int steps = bars * BarSteps;
            string suffix = steps > Song.LengthSteps ? " (extend song)" : "";
            AddAction(menu, bars + (bars == 1 ? " bar" : " bars") + suffix, (_, _) => SetLoopLength(steps));
        }
        AddAction(menu, "Whole song", (_, _) => SetLoopLength(Song.LengthSteps));
        menu.IsOpen = true;
    }

    void SetLoopLength(int steps)
    {
        if (steps > Song.LengthSteps)
        {
            Song.LengthSteps = steps;
            SongEdited("extend song");
        }
        int start = Math.Min(Roll.HasLoop ? Roll.LoopFrom : 0, Song.LengthSteps - steps);
        Roll.Marker = start;
        Roll.LoopFrom = start;
        Roll.LoopTo = start + steps;
        Roll.InvalidateVisual();
        Drums.InvalidateVisual();
        UpdatePlayTip();
        UpdateHint();
        ZoomFit();
        if (_audio.IsPlaying || _rendering) Try(PlayFromMarker);
    }

    void UpdateLoopUi()
    {
        if (Song == null) return;
        bool range = Roll.HasLoop;
        int steps = range ? Roll.LoopTo - Roll.LoopFrom : Song.LengthSteps;
        int bars = steps / BarSteps;
        LoopLengthButton.Content = steps % BarSteps == 0 ? bars + (bars == 1 ? " bar ▾" : " bars ▾") : $"{steps} steps ▾";
        LoopBox.IsChecked = range || Song.Loop;
        if (ExportButton.IsEnabled)
            ExportButton.Content = range || Song.Loop ? "Export Loop" : "Export Song";
    }

    void ExportOptions_Click(object sender, RoutedEventArgs e)
    {
        var menu = Dropdown(sender);
        AddAction(menu, "Export full song (WAV, MP3 or MIDI)…", ExportFull_Click);
        menu.IsOpen = true;
    }
}
