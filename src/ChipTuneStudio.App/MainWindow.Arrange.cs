using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using ChipTuneStudio.App.Audio;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App;

// Arranging by hand: the channel list (select, rename, mute, solo), the BARS menu (bar operations on all channels,
// channel copy, transpose, song length), solo (playback only), the mixer overlay and the resizable / collapsible
// side panels.
public partial class MainWindow
{
    // ------------------------------------------------------------------ channel list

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
            var spec = i < Console.ChannelCount(Song) ? Console.SpecOf(Song, i) : null;

            var cursor = new PixelText { Text = "▶", Foreground = Gold, Margin = new Thickness(0, 0, 5, 0) };
            var name = new PixelText { Text = ch.Name, Foreground = new SolidColorBrush(color), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Double-click to rename the channel" };
            var head = new DockPanel { LastChildFill = true };

            Button Small(string text, bool on, string tip, Brush onBrush)
            {
                var b = new Button { Content = text, Padding = new Thickness(5, 2, 4, 1), Margin = new Thickness(3, 0, 0, 0), MinWidth = 24, ToolTip = tip, Focusable = false };
                b.Foreground = on ? onBrush : Brushes.White;
                b.Opacity = on ? 1 : 0.6;
                DockPanel.SetDock(b, Dock.Right);
                return b;
            }
            var mute = Small("M", ch.Muted, "Mute this channel (M mutes the selected channel). Saved with the song", WarmBrush);
            mute.Click += (_, _) => ToggleMute(index);
            var solo = Small("S", _solo.Contains(i), "Solo: hear only the soloed channels when playing (S solos the selected channel). Not saved, exports ignore it", Gold);
            solo.Click += (_, _) => ToggleSolo(index);
            head.Children.Add(mute);
            head.Children.Add(solo);
            if (Console.FlexibleChannels && TrackOps.IsExtra(Console, i)) head.Children.Add(RemoveTrackButton(index));
            int poly = spec?.Polyphony ?? 1;
            if (poly > 1 || Console.FlexibleChannels)
            {
                var badge = VoicesBadge(index, poly);
                DockPanel.SetDock(badge, Dock.Right);
                head.Children.Add(badge);
            }
            DockPanel.SetDock(cursor, Dock.Left);
            head.Children.Add(cursor);
            head.Children.Add(name);
            name.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { e.Handled = true; BeginRenameChannel(index, head, name); } };

            var instrument = new ComboBox { ItemsSource = Song.Instruments, SelectedItem = Song.FindInstrument(ch.Instrument), Margin = new Thickness(0, 5, 0, 0), ToolTip = "The channel's instrument (notes can override it one by one)" };
            instrument.SelectionChanged += (_, _) =>
            {
                if (_updating || instrument.SelectedItem is not Instrument ins) return;
                ch.Instrument = ins.Id; _dirty = true; _handEdited = true; UpdateTitle();
                Commit("change instrument of " + ch.Name);
                RefreshDrums();
                if (index == _selectedChannel) SelectInstrument(ins.Id);
            };
            var volLabel = new PixelText { Text = "VOL", Foreground = Sky, Margin = new Thickness(0, 0, 6, 0) };
            var volume = new Slider { Minimum = 0, Maximum = ch.Volume > 1 ? Math.Max(2, Math.Ceiling(ch.Volume)) : 1, Value = double.IsFinite(ch.Volume) ? ch.Volume : 1, Margin = new Thickness(0, 0, 8, 0), ToolTip = ch.Volume > 1 ? "Channel volume (this track is boosted above 1, so the gauge has a wider range)" : "Channel volume (the MIXER has pan and effect sends)", VerticalAlignment = VerticalAlignment.Center };
            volume.ValueChanged += (_, _) => { if (_updating) return; ch.Volume = volume.Value; MarkEdited("change volume of " + ch.Name); };
            var count = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xC4, 0xF8)), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right };
            var second = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            DockPanel.SetDock(volLabel, Dock.Left);
            DockPanel.SetDock(count, Dock.Right);
            second.Children.Add(volLabel);
            second.Children.Add(count);
            second.Children.Add(volume);

            var stack = new StackPanel();
            stack.Children.Add(head);
            stack.Children.Add(instrument);
            stack.Children.Add(second);
            AddChannelBadges(stack, ch);
            var row = new Border
            {
                Child = stack, Padding = new Thickness(7, 7, 7, 8), Margin = new Thickness(0, 0, 4, 5), CornerRadius = new CornerRadius(3),
                BorderBrush = new SolidColorBrush(color), BorderThickness = new Thickness(4, 0, 0, 0), Cursor = Cursors.Hand,
                Opacity = _solo.Count > 0 && !_solo.Contains(i) || ch.Muted ? 0.6 : 1,
            };
            row.PreviewMouseLeftButtonDown += (_, _) => SelectChannel(index);
            _channelRows.Add(row);
            _channelCounts.Add(count);
            _channelCursors.Add(cursor);
            ChannelPanel.Children.Add(row);
        }
        AddTrackRow();
        UpdateCounts();
        HighlightChannel();
        SoloTag.Visibility = _solo.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>One line of small tags under a channel: effect sends in use, ducking, automation, EQ (the controls are in the MIXER).</summary>
    void AddChannelBadges(StackPanel stack, Channel ch)
    {
        var badges = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        void Badge(string text, Brush brush, string tip) =>
            badges.Children.Add(new PixelText { Text = text, Foreground = brush, Margin = new Thickness(0, 0, 10, 0), ToolTip = tip });
        if (ch.ReverbSend > 0 || ch.DelaySend > 0 || ch.ChorusSend > 0)
            Badge("FX", Sky, string.Create(CultureInfo.InvariantCulture, $"Effect sends: reverb {ch.ReverbSend:0.00}, delay {ch.DelaySend:0.00}, chorus {ch.ChorusSend:0.00} - change them in the MIXER"));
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

    void BeginRenameChannel(int index, DockPanel head, PixelText name)
    {
        var ch = Song.Channels[index];
        var box = new TextBox { Text = ch.Name, MaxLength = 24, Margin = new Thickness(0), Padding = new Thickness(2, 0, 2, 0) };
        int at = head.Children.IndexOf(name);
        if (at < 0) return;
        head.Children.RemoveAt(at);
        head.Children.Add(box);
        bool done = false;
        void Finish(bool keep)
        {
            if (done) return;
            done = true;
            string text = box.Text.Trim();
            if (keep && text.Length > 0 && text != ch.Name)
            {
                string old = ch.Name;
                ch.Name = text;
                SongEdited($"rename channel {old} to {text}");
            }
            else RebuildChannels();
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Finish(true); e.Handled = true; } else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; } };
        box.LostKeyboardFocus += (_, _) => Finish(true);
        Dispatcher.BeginInvoke(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
    }

    /// <summary>Things that follow the selected channel (called by SelectChannel).</summary>
    void OnChannelSelected()
    {
        RefreshDrums();
        if (DrumsVisible) { Playhead.Height = Drums.Height; SyncRollView(); }
        if (_selectedChannel < Song.Channels.Count && Song.FindInstrument(Song.Channels[_selectedChannel].Instrument) is { } ins && SelectedInstrument?.Id != ins.Id)
            SelectInstrument(ins.Id);
        if (IsDrumChannel(_selectedChannel) && !DrumsVisible && !_scriptVisible && !_drumTipShown)
        {
            _drumTipShown = true;
            ShowStatus("DRUM CHANNEL · D OPENS THE DRUM GRID");
        }
        UpdateMixerSelection();
    }

    bool _drumTipShown;

    // ------------------------------------------------------------------ mute and solo

    readonly HashSet<int> _solo = new();
    (int from, int to, bool? loop)? _playArgs;

    void ToggleMute(int index)
    {
        if (index < 0 || index >= Song.Channels.Count) return;
        var ch = Song.Channels[index];
        ch.Muted = !ch.Muted;
        _dirty = true; _handEdited = true; UpdateTitle();
        Commit(ch.Muted ? "mute " + ch.Name : "unmute " + ch.Name);
        RebuildChannels();
        Roll.InvalidateVisual();
        RefreshMixerIfOpen();
        RestartIfPlaying();
        ShowStatus((ch.Muted ? "MUTED " : "UNMUTED ") + ch.Name.ToUpperInvariant());
    }

    /// <summary>Solo is a listening aid: it changes what PLAY renders, never the song (so it is not saved and not undone).</summary>
    void ToggleSolo(int index)
    {
        if (index < 0 || index >= Song.Channels.Count) return;
        if (!_solo.Remove(index)) _solo.Add(index);
        RebuildChannels();
        RefreshMixerIfOpen();
        RestartIfPlaying();
        ShowStatus(_solo.Count == 0 ? "SOLO OFF" : "SOLO: " + string.Join(", ", _solo.OrderBy(i => i).Where(i => i < Song.Channels.Count).Select(i => Song.Channels[i].Name.ToUpperInvariant())));
    }

    void SoloTag_Click(object sender, MouseButtonEventArgs e)
    {
        _solo.Clear();
        RebuildChannels();
        RefreshMixerIfOpen();
        RestartIfPlaying();
        ShowStatus("SOLO OFF");
    }

    /// <summary>Apply the listening aids (solo, muted drum rows) to the copy of the song that is about to be rendered for playback.</summary>
    void PreparePlayback(Song copy)
    {
        _solo.RemoveWhere(i => i >= copy.Channels.Count);
        BarOps.ApplySolo(copy, _solo);
        foreach (var (c, rows) in _rowMutes)
        {
            if (rows.Count == 0 || c >= copy.Channels.Count) continue;
            var ch = copy.Channels[c];
            ch.Notes.RemoveAll(n => rows.Contains((n.Instrument ?? ch.Instrument, n.Pitch)));
        }
    }

    /// <summary>Playing audio is pre-rendered: after a change that should be heard at once, render again from where the playhead is.</summary>
    void RestartIfPlaying()
    {
        if (!_audio.IsPlaying || _playArgs is not { } a || _audio.CurrentStep is not { } step) return;
        bool looping = a.loop == true && a.to > a.from;
        Try(() => StartPlayback(looping ? a.from : Math.Clamp((int)step, 0, Math.Max(0, Song.LengthSteps - 1)), a.to, a.loop));
    }

    // ------------------------------------------------------------------ BARS menu

    SongClip? _barClip;

    /// <summary>The range bar commands work on: the loop range when one is set, else the bar the marker is in.</summary>
    (int from, int to) BarRange()
    {
        if (Roll.HasLoop) return (Roll.LoopFrom, Math.Min(Roll.LoopTo, Song.LengthSteps));
        int bar = BarSteps, from = Math.Min(Roll.Marker, Math.Max(0, Song.LengthSteps - 1)) / bar * bar;
        return (from, Math.Min(Song.LengthSteps, from + bar));
    }

    string RangeName((int from, int to) r)
    {
        int bar = BarSteps;
        if (r.from % bar == 0 && r.to % bar == 0)
            return r.to - r.from == bar ? $"bar {r.from / bar + 1}" : $"bars {r.from / bar + 1}-{r.to / bar}";
        return $"steps {r.from}-{r.to}";
    }

    void RegisterArrangeCommands()
    {
        const ModifierKeys cs = Ctrl | Shift;
        RegisterCommand("bars.copy", "BARS (ALL CHANNELS)", "Copy the loop range / the marker's bar of every channel", "Ctrl+Shift+C", CopyBars, false, (Key.C, cs));
        RegisterCommand("bars.paste", "BARS (ALL CHANNELS)", "Paste the copied bars at the marker (replaces what is there)", "Ctrl+Shift+V", () => PasteBars(false), false, (Key.V, cs));
        RegisterCommand("bars.duplicate", "BARS (ALL CHANNELS)", "Duplicate the range right after itself", "Ctrl+Shift+D", DuplicateBars, false, (Key.D, cs));
        RegisterCommand("bars.insert", "BARS (ALL CHANNELS)", "Insert empty bars before the range", "Ctrl+Shift+I", InsertBars, false, (Key.I, cs));
        RegisterCommand("bars.delete", "BARS (ALL CHANNELS)", "Delete the range (the rest of the song moves left)", "Ctrl+Shift+Del", DeleteBars, false, (Key.Delete, cs));
        RegisterCommand("channel.mute", "CHANNELS", "Mute / unmute the selected channel", "M", () => ToggleMute(_selectedChannel), false, (Key.M, None));
        RegisterCommand("channel.solo", "CHANNELS", "Solo the selected channel (playback only)", "S", () => ToggleSolo(_selectedChannel), false, (Key.S, None));
        RegisterCommand("channel.prev", "CHANNELS", "Select the previous / next channel", "PgUp / PgDn", () => SelectChannel(Math.Max(0, _selectedChannel - 1)), false, (Key.PageUp, None));
        RegisterCommand("channel.next", "CHANNELS", "", "", () => SelectChannel(Math.Min(Song.Channels.Count - 1, _selectedChannel + 1)), false, (Key.PageDown, None));
        RegisterCommand("transpose.up", "CHANNELS", "Transpose the selection (or the whole channel) an octave", "Ctrl+↑ ↓", () => TransposeBy(12), false, (Key.Up, Ctrl));
        RegisterCommand("transpose.down", "CHANNELS", "", "", () => TransposeBy(-12), false, (Key.Down, Ctrl));
        RegisterCommand("panel.left", "VIEW", "Hide / show the channel list", "F2", () => TogglePanel(true), true, (Key.F2, None));
        RegisterCommand("panel.right", "VIEW", "Hide / show the instrument panel", "F3", () => TogglePanel(false), true, (Key.F3, None));
        RegisterCommand("mixer", "VIEW", "Mixer", "F4", ToggleMixer, true, (Key.F4, None));
    }

    void Bars_Click(object sender, RoutedEventArgs e)
    {
        var range = BarRange();
        string what = RangeName(range);
        var menu = new ContextMenu { PlacementTarget = BarsButton, Placement = PlacementMode.Bottom };
        MenuItem Item(ItemsControl parent, string header, string gesture, Action run, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, InputGestureText = gesture, IsEnabled = enabled };
            mi.Click += (_, _) => run();
            parent.Items.Add(mi);
            return mi;
        }
        menu.Items.Add(new MenuItem { Header = (Roll.HasLoop ? "Loop range: " : "At the marker: ") + what + "   (drag on the ruler to choose a range)", IsEnabled = false });
        menu.Items.Add(new Separator());
        Item(menu, $"Copy {what} of all channels", "Ctrl+Shift+C", CopyBars);
        Item(menu, _barClip == null ? "Paste at the marker" : $"Paste {_barClip.Length / BarSteps} bar(s) at the marker (replace)", "Ctrl+Shift+V", () => PasteBars(false), _barClip != null);
        Item(menu, "Paste at the marker and push the rest right", "", () => PasteBars(true), _barClip != null);
        Item(menu, $"Duplicate {what}", "Ctrl+Shift+D", DuplicateBars);
        Item(menu, $"Insert empty bar(s) before {what}", "Ctrl+Shift+I", InsertBars);
        Item(menu, $"Delete {what}", "Ctrl+Shift+Del", DeleteBars);
        menu.Items.Add(new Separator());
        Item(menu, "Add an empty bar at the end", "", () => { Song.LengthSteps = Math.Min(SongValidator.MaxSteps, Song.LengthSteps + BarSteps); SongEdited("add a bar at the end"); });
        Item(menu, "Double the song (repeat everything)", "", () =>
        {
            int n = BarOps.Duplicate(Song, 0, Song.LengthSteps, SongValidator.MaxSteps);
            if (n < 0) { ShowStatus("THE SONG WOULD GET TOO LONG", true); return; }
            SongEdited("double the song");
            ShowStatus($"SONG DOUBLED: {Song.LengthSteps / BarSteps} BARS");
        });
        Item(menu, "Trim the song to its last note", "", () =>
        {
            int len = BarOps.LengthOfNotes(Song, BarSteps);
            if (len == Song.LengthSteps) { ShowStatus("THE SONG ALREADY ENDS AFTER ITS LAST NOTE"); return; }
            Song.LengthSteps = len;
            SongEdited("trim the song to the last note");
            ShowStatus($"SONG LENGTH: {len / BarSteps} BARS");
        });
        menu.Items.Add(new Separator());
        var src = Song.Channels[_selectedChannel];
        var copyTo = new MenuItem { Header = $"Copy {src.Name} ({what}) to channel" };
        for (int i = 0; i < Song.Channels.Count && i < Console.ChannelCount(Song); i++)
        {
            if (i == _selectedChannel) continue;
            int target = i;
            Item(copyTo, Song.Channels[i].Name, "", () =>
            {
                var report = BarOps.CopyChannel(Song, Console, _selectedChannel, target, range.from, range.to, SongValidator.MaxSteps);
                if (report.Placed == 0 && report.Dropped == 0) { ShowStatus($"{src.Name.ToUpperInvariant()} HAS NO NOTES IN {what.ToUpperInvariant()}"); return; }
                SongEdited($"copy {src.Name} to {Song.Channels[target].Name}");
                ReportPlaced("COPIED TO " + Song.Channels[target].Name.ToUpperInvariant() + ":", report);
            });
        }
        menu.Items.Add(copyTo);
        var tr = new MenuItem { Header = Roll.Selection.Count > 0 && !DrumsVisible ? "Transpose the selection" : $"Transpose {src.Name}" };
        foreach (var (label, semis) in new[] { ("Octave up", 12), ("Octave down", -12), ("Fifth up (+7)", 7), ("Fifth down (-7)", -7), ("Semitone up", 1), ("Semitone down", -1) })
            Item(tr, label, semis == 12 ? "Ctrl+↑" : semis == -12 ? "Ctrl+↓" : "", () => TransposeBy(semis));
        menu.Items.Add(tr);
        menu.IsOpen = true;
    }

    void CopyBars()
    {
        var r = BarRange();
        _barClip = BarOps.Copy(Song, r.from, r.to);
        ShowStatus($"COPIED {RangeName(r).ToUpperInvariant()} OF ALL CHANNELS ({_barClip.NoteCount} NOTES) · CTRL+SHIFT+V PASTES AT THE MARKER");
    }

    void PasteBars(bool insert)
    {
        if (_barClip == null) { ShowStatus("NO BARS COPIED YET (CTRL+SHIFT+C)"); return; }
        // whole bars go to the start of the marker's bar, so the song stays in whole bars
        int at = _barClip.Length % BarSteps == 0 ? Roll.Marker / BarSteps * BarSteps : Roll.Marker;
        if (insert && Song.LengthSteps + _barClip.Length > SongValidator.MaxSteps) { ShowStatus("THE SONG WOULD GET TOO LONG", true); return; }
        int n = BarOps.Paste(Song, _barClip, at, insert, SongValidator.MaxSteps);
        Roll.Marker = Math.Min(Song.LengthSteps - 1, at + _barClip.Length);
        SongEdited(insert ? "paste bars (insert)" : "paste bars");
        ShowStatus($"PASTED {n} NOTES AT {Where(at).ToUpperInvariant()}");
    }

    void DuplicateBars()
    {
        var r = BarRange();
        int n = BarOps.Duplicate(Song, r.from, r.to, SongValidator.MaxSteps);
        if (n < 0) { ShowStatus("THE SONG WOULD GET TOO LONG", true); return; }
        int len = r.to - r.from;
        if (Roll.HasLoop) { Roll.LoopFrom += len; Roll.LoopTo += len; } else Roll.Marker = r.to;
        SongEdited("duplicate " + RangeName(r));
        ShowStatus($"DUPLICATED {RangeName(r).ToUpperInvariant()} ({n} NOTES)");
    }

    void InsertBars()
    {
        var r = BarRange();
        int n = BarOps.Insert(Song, r.from, r.to - r.from, SongValidator.MaxSteps);
        if (n <= 0) { ShowStatus("THE SONG CANNOT GET ANY LONGER", true); return; }
        SongEdited("insert bars before " + RangeName(r));
        ShowStatus($"INSERTED {Math.Max(1, n / BarSteps)} EMPTY BAR(S) AT {Where(r.from).ToUpperInvariant()}");
    }

    void DeleteBars()
    {
        var r = BarRange();
        if (r.to - r.from >= Song.LengthSteps) { ShowStatus("THAT WOULD DELETE THE WHOLE SONG - USE NEW INSTEAD", true); return; }
        int n = BarOps.Delete(Song, r.from, r.to, BarSteps);
        Roll.LoopFrom = Roll.LoopTo = 0;
        Roll.Marker = Math.Min(r.from, Song.LengthSteps - 1);
        SongEdited("delete " + RangeName(r));
        ShowStatus($"DELETED {RangeName(r).ToUpperInvariant()} ({n} NOTES)");
    }

    /// <summary>Transpose the roll's selection, or - without one - every note of the selected channel.</summary>
    void TransposeBy(int semitones)
    {
        if (_selectedChannel >= Console.ChannelCount(Song)) return;
        var spec = Console.SpecOf(Song, _selectedChannel);
        var ch = Song.Channels[_selectedChannel];
        if (Roll.Selection.Count > 0 && !DrumsVisible) { Roll.MoveSelection(0, semitones); return; }
        if (ch.Notes.Count == 0) { ShowStatus("THIS CHANNEL HAS NO NOTES"); return; }
        int folded = BarOps.Transpose(ch.Notes, semitones, Math.Max(PianoRoll.MinPitch, spec.MinNote), Math.Min(PianoRoll.MaxPitch, spec.MaxNote));
        var settled = NoteEdit.Settle(ch, ch.Notes.ToList(), Math.Max(1, spec.Polyphony));
        SongEdited($"transpose {ch.Name} by {semitones:+0;-0}");
        ShowStatus($"{ch.Name.ToUpperInvariant()} TRANSPOSED {semitones:+0;-0} SEMITONES" + (folded > 0 ? $" · {folded} NOTE(S) FOLDED BACK INTO THE RANGE" : ""), folded > 0);
        _ = settled;
    }

    // ------------------------------------------------------------------ side panels

    bool _leftShown = true, _rightShown = true, _userSized;
    double _leftWidth = 300, _rightWidth = 330;

    void LeftToggle_Click(object sender, RoutedEventArgs e) => TogglePanel(true);
    void RightToggle_Click(object sender, RoutedEventArgs e) => TogglePanel(false);

    void TogglePanel(bool left)
    {
        if (left) _leftShown = !_leftShown; else _rightShown = !_rightShown;
        UpdateResponsiveLayout();
    }

    void Split_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        _userSized = true;
        if (_leftShown) _leftWidth = LeftCol.ActualWidth;
        if (RightCol.ActualWidth > 0) _rightWidth = RightCol.ActualWidth;
    }

    /// <summary>
    /// Side panel widths follow the window until the user drags a splitter; F2 / F3 (or the ◀ ▶ buttons) hide a panel
    /// to give the notes the room. In a narrow window the instrument panel also steps aside for the script editor.
    /// </summary>
    void UpdateResponsiveLayout()
    {
        if (LeftCol == null) return;
        double w = ActualWidth;
        if (!_userSized)
        {
            _leftWidth = w < 1200 ? 228 : w < 1420 ? 250 : 300;
            _rightWidth = w < 1200 ? 262 : w < 1420 ? 292 : 330;
        }
        bool right = _rightShown && !(_scriptVisible && w < 1180);
        void Set(ColumnDefinition col, FrameworkElement panel, GridSplitter split, bool show, double width, double min)
        {
            col.MinWidth = show ? min : 0;
            col.Width = new GridLength(show ? Math.Max(min, width) : 0);
            panel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            split.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }
        Set(LeftCol, ChannelsPanel, LeftSplit, _leftShown, _leftWidth, 210);
        Set(RightCol, InstrumentPanel, RightSplit, right, _rightWidth, 250);
        ChipText.MaxHeight = ActualHeight < 800 ? 32 : 78;
        LeftToggle.Content = _leftShown ? "◀" : "▶";
        RightToggle.Content = right ? "▶" : "◀";
        LeftToggle.Opacity = _leftShown ? 0.75 : 1;
        RightToggle.Opacity = right ? 0.75 : 1;
        LayoutOverlay();
    }

    // ------------------------------------------------------------------ mixer

    RenderAnalysis? _mixerLevels;
    bool _mixerStale, _mixerMeasuring;
    readonly List<Border> _mixerRows = new();
    DispatcherTimer? _channelSync;

    void Mixer_Click(object sender, RoutedEventArgs e) => ToggleMixer();

    public void ShowMixer() { if (_overlayKind != "mixer") ToggleMixer(); }

    void ToggleMixer()
    {
        if (_overlayKind == "mixer") { CloseOverlay(); return; }
        ShowOverlay("mixer", "♪ MIXER · " + Song.Name, BuildMixer());
        if (_mixerLevels == null || _mixerStale) MeasureMixer();
    }

    void RefreshMixerIfOpen()
    {
        if (_overlayKind == "mixer") OverlayBody.Child = BuildMixer();
    }

    void UpdateMixerSelection()
    {
        for (int i = 0; i < _mixerRows.Count; i++)
            _mixerRows[i].Background = new SolidColorBrush(i == _selectedChannel ? Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x30, 0x08, 0x08, 0x30));
    }

    /// <summary>A mixer control changed the song: one undo step per drag, the channel list follows a moment later.</summary>
    void MixerEdited(string label)
    {
        MarkEdited(label);
        _mixerStale = true;
        _channelSync ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _channelSync.Stop();
        _channelSync.Tick -= ChannelSyncTick;
        _channelSync.Tick += ChannelSyncTick;
        _channelSync.Start();
    }

    void ChannelSyncTick(object? sender, EventArgs e)
    {
        _channelSync?.Stop();
        bool was = _updating;
        _updating = true;
        try { RebuildChannels(); } finally { _updating = was; }
    }

    void MeasureMixer()
    {
        if (_mixerMeasuring) return;
        Song song;
        try { song = ProjectIO.Clone(Song); } catch { return; }
        if (song.DurationSeconds > SongValidator.MaxSeconds) return;
        var con = Console;
        _mixerMeasuring = true;
        Task.Run(() => MixAdvisor.Analyze(song, con)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            _mixerMeasuring = false;
            if (t.IsFaulted) return;
            _mixerLevels = t.Result;
            _mixerStale = false;
            RefreshMixerIfOpen();
        }));
    }

    UIElement BuildMixer()
    {
        _mixerRows.Clear();
        var fx = Song.Fx;
        bool rev = fx?.Reverb is { Enabled: true }, dly = fx?.Delay is { Enabled: true }, cho = fx?.Chorus is { Enabled: true };
        var root = new StackPanel();
        var grid = new Grid();
        double[] widths = { 112, 30, 30, 132, 36, 88, 42, 66, 66, 66, 126, 46, 150 };
        foreach (double w in widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        int rowIndex = 0;
        void Cell(UIElement el, int col, int span = 1)
        {
            Grid.SetRow(el, rowIndex); Grid.SetColumn(el, col); Grid.SetColumnSpan(el, span);
            grid.Children.Add(el);
        }
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Head(string text, int col, string tip, int span = 1) =>
            Cell(new PixelText { Text = text, Foreground = Sky, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 0, 0, 6), ToolTip = tip }, col, span);
        Head("CHANNEL", 0, "Click a row to select the channel");
        Head("M", 1, "Mute (saved with the song)");
        Head("S", 2, "Solo (playback only)");
        Head("VOLUME", 3, "Channel volume: 1.00 is the normal level, up to 2.00 boosts", 2);
        Head("PAN", 5, Console.Stereo ? "Left / right position" : "This console is mono", 2);
        Head(rev ? "REV" : "REV ·", 7, "Send to the song's reverb" + (rev ? "" : " - the song has no active reverb (switch it on in FX)"));
        Head(dly ? "DLY" : "DLY ·", 8, "Send to the song's delay" + (dly ? "" : " - the song has no active delay (switch it on in FX)"));
        Head(cho ? "CHO" : "CHO ·", 9, "Send to the song's chorus" + (cho ? "" : " - the song has no active chorus (switch it on in FX)"));
        Head(_mixerStale ? "LEVEL (OLD)" : "LEVEL", 10, "Loudness (bar) and peak (tick) of each channel over the whole song, from the last MEASURE", 2);

        for (int i = 0; i < Song.Channels.Count; i++)
        {
            int index = i;
            var ch = Song.Channels[i];
            var spec = i < Console.ChannelCount(Song) ? Console.SpecOf(Song, i) : null;
            var color = PianoRoll.ChannelColors[i % PianoRoll.ChannelColors.Length];
            rowIndex++;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var back = new Border { CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 1, 0, 1), BorderBrush = new SolidColorBrush(color), BorderThickness = new Thickness(4, 0, 0, 0), Cursor = Cursors.Hand };
            back.MouseLeftButtonDown += (_, _) => SelectChannel(index);
            Cell(back, 0, widths.Length);
            _mixerRows.Add(back);

            var name = new PixelText { Text = ch.Name, Foreground = new SolidColorBrush(color), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(10, 7, 4, 7), ClipToBounds = true, IsHitTestVisible = false, Opacity = _solo.Count > 0 && !_solo.Contains(i) || ch.Muted ? 0.55 : 1 };
            Cell(name, 0);

            Button Toggle(string text, bool on, Brush onBrush, string tip, Action run)
            {
                var b = new Button { Content = text, Padding = new Thickness(5, 2, 4, 1), Margin = new Thickness(1, 3, 1, 3), ToolTip = tip, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
                b.Foreground = on ? onBrush : Brushes.White; b.Opacity = on ? 1 : 0.55;
                b.Click += (_, _) => run();
                return b;
            }
            Cell(Toggle("M", ch.Muted, WarmBrush, "Mute " + ch.Name, () => ToggleMute(index)), 1);
            Cell(Toggle("S", _solo.Contains(i), Gold, "Solo " + ch.Name + " (playback only)", () => ToggleSolo(index)), 2);

            (Slider slider, TextBlock text) Fader(double min, double max, double value, string format, string tip, bool enabled, Action<double> set, string label, int col, double snapTo = double.NaN)
            {
                var number = new TextBlock { FontSize = 11, Foreground = Soft, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = enabled ? 1 : 0.4 };
                var s = new Slider { Minimum = min, Maximum = max, Value = double.IsFinite(value) ? Math.Clamp(value, min, max) : min, Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = tip, IsEnabled = enabled, Opacity = enabled ? 1 : 0.35 };
                string Show(double v) => v.ToString(format, CultureInfo.InvariantCulture);
                number.Text = Show(s.Value);
                s.ValueChanged += (_, _) =>
                {
                    if (_updating) return;
                    double v = Math.Round(s.Value, 2);
                    if (!double.IsNaN(snapTo) && Math.Abs(v - snapTo) < (max - min) * 0.03) v = snapTo; // a little detent at the neutral value
                    set(v);
                    number.Text = Show(v);
                    MixerEdited(label);
                };
                s.MouseDoubleClick += (_, _) => { if (!double.IsNaN(snapTo)) s.Value = snapTo; };
                Cell(s, col);
                return (s, number);
            }
            var vol = Fader(0, 2, ch.Volume, "0.00", "Volume of " + ch.Name + " (double-click: back to 1.00)", true, v => ch.Volume = v, "change volume of " + ch.Name, 3, 1);
            Cell(vol.text, 4);
            bool canPan = Console.Stereo && spec?.FixedPan == null;
            var pan = Fader(-1, 1, ch.Pan, "+0.00;-0.00;0.00", canPan ? "Pan of " + ch.Name + ": -1 left .. +1 right (double-click: centre)" : spec?.FixedPan != null ? "This channel has a fixed position on this console" : "This console is mono", canPan, v => ch.Pan = v, "change pan of " + ch.Name, 5, 0);
            Cell(pan.text, 6);
            Fader(0, 1, ch.ReverbSend, "0.00", "Reverb send of " + ch.Name + (rev ? "" : " - no active reverb in this song (FX)"), true, v => ch.ReverbSend = v, "change reverb send of " + ch.Name, 7).slider.Opacity = rev ? 1 : 0.5;
            Fader(0, 1, ch.DelaySend, "0.00", "Delay send of " + ch.Name + (dly ? "" : " - no active delay in this song (FX)"), true, v => ch.DelaySend = v, "change delay send of " + ch.Name, 8).slider.Opacity = dly ? 1 : 0.5;
            Fader(0, 1, ch.ChorusSend, "0.00", "Chorus send of " + ch.Name + (cho ? "" : " - no active chorus in this song (FX)"), true, v => ch.ChorusSend = v, "change chorus send of " + ch.Name, 9).slider.Opacity = cho ? 1 : 0.5;

            var level = _mixerLevels?.Channels.FirstOrDefault(c => c.Index == i);
            Cell(Meter(level), 10);
            Cell(new TextBlock { Text = level?.RmsDb is { } db ? db.ToString("0", CultureInfo.InvariantCulture) + " dB" : "-", FontSize = 11, Foreground = Soft, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0), Opacity = _mixerStale ? 0.5 : 1 }, 11);

            var tags = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = true };
            if (ch.Duck != null) tags.Children.Add(new PixelText { Text = "DUCK", Foreground = Gold, Margin = new Thickness(0, 0, 6, 0), ToolTip = "Sidechain ducking (set by Claude or a script)" });
            if (ch.Eq != null) tags.Children.Add(new PixelText { Text = "EQ", Foreground = Soft, Margin = new Thickness(0, 0, 6, 0), ToolTip = "Channel EQ (set by Claude or a script)" });
            if (ch.Automation is { Count: > 0 }) tags.Children.Add(new PixelText { Text = "AUTO", Foreground = Sky, ToolTip = "Automation lanes: a volume / pan lane overrides the fader while it has points" });
            Cell(tags, 12);
        }
        UpdateMixerSelection();
        root.Children.Add(grid);

        // master
        var a = _mixerLevels;
        var master = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(buttons, Dock.Right);
        Button Act(string text, string tip, Action run)
        {
            var b = new Button { Content = text, ToolTip = tip, Focusable = false };
            b.Click += (_, _) => run();
            buttons.Children.Add(b);
            return b;
        }
        Act(_mixerMeasuring ? "MEASURING…" : "MEASURE", "Render the song and measure the level of every channel again", MeasureMixer).IsEnabled = !_mixerMeasuring;
        Act("ANALYSIS", "Full mix analysis: loudness, spectrum and hints", () => ShowMixPanel());
        Act("FX", "Song effects: reverb, delay, chorus, compressor, limiter", ShowFxPanel);
        master.Children.Add(buttons);
        master.Children.Add(new PixelText { Text = "MASTER", Foreground = Gold, Margin = new Thickness(4, 0, 12, 0) });
        string stats = a == null ? (_mixerMeasuring ? "measuring…" : "press MEASURE to see the levels")
            : $"{Db(a.Lufs)} LUFS   ·   peak {Db(a.PeakDb)} dB   ·   " + (a.LimiterMode == "lookahead" ? $"limiter -{Db(a.LimiterGainReductionDb)} dB" : a.LimiterOverdriven ? "output clipper too hot - lower the volumes or switch the LIMITER on in FX" : "output ok")
              + (a.ClippedSamples > 0 ? $"   ·   {a.ClippedSamples} clipped samples" : "") + (_mixerStale ? "   (before your last change)" : "");
        master.Children.Add(new TextBlock { Text = stats, Foreground = a != null && (a.LimiterOverdriven || a.ClippedSamples > 0) ? WarmBrush : Soft, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        root.Children.Add(master);
        if (_solo.Count > 0)
            root.Children.Add(new TextBlock { Text = "Solo is on: PLAY only renders the soloed channels. Exports, the saved song and the level meters always use every channel.", Foreground = Gold, FontSize = 11, Margin = new Thickness(4, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
        return root;
    }

    /// <summary>Level bar of one channel: RMS as the bar (-48..0 dB), peak as a tick.</summary>
    FrameworkElement Meter(ChannelLevel? level)
    {
        const double width = 120;
        var canvas = new Canvas { Width = width, Height = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0), Opacity = _mixerStale ? 0.5 : 1 };
        canvas.Children.Add(new Rectangle { Width = width, Height = 12, Fill = new SolidColorBrush(Color.FromRgb(0x06, 0x06, 0x20)), Stroke = new SolidColorBrush(Color.FromRgb(0x40, 0x4C, 0xA8)), StrokeThickness = 1 });
        if (level == null) return canvas;
        double X(double? db) => db is { } d ? Math.Clamp((d + 48) / 48, 0, 1) * (width - 2) : 0;
        double w = X(level.RmsDb);
        bool hot = level.PeakDb is > -1;
        if (w > 0)
        {
            var bar = new Rectangle { Width = w, Height = 10, Fill = hot ? WarmBrush : level.RmsDb > -14 ? Gold : OkBrush };
            Canvas.SetLeft(bar, 1); Canvas.SetTop(bar, 1);
            canvas.Children.Add(bar);
        }
        if (level.PeakDb != null)
        {
            var tick = new Rectangle { Width = 2, Height = 10, Fill = Brushes.White };
            Canvas.SetLeft(tick, Math.Max(1, X(level.PeakDb) - 1)); Canvas.SetTop(tick, 1);
            canvas.Children.Add(tick);
        }
        canvas.ToolTip = string.Create(CultureInfo.InvariantCulture, $"{level.Name}: loudness {Db(level.RmsDb)} dB RMS, peak {Db(level.PeakDb)} dB{(level.Muted ? " (muted)" : "")}");
        return canvas;
    }

    /// <summary>Everything in this file and the drum grid that depends on the song (called at the end of RefreshAll).</summary>
    void RefreshArrange()
    {
        _solo.RemoveWhere(i => i >= Song.Channels.Count);
        RefreshDrums();
        UpdateGuide();
        _mixerStale = true;
        if (_overlayKind == "mixer") { OverlayTitle.Text = "♪ MIXER · " + Song.Name; OverlayBody.Child = BuildMixer(); }
    }
}
