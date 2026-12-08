using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App;

// Tracks of the studio console: "+ TRACK" under the channel list, remove (×) on added tracks, and the voices
// (×8) badge that sets how many notes a track plays at once. The classic consoles keep the channels of their chip.
public partial class MainWindow
{
    static readonly int[] VoiceChoices = { 1, 2, 4, 6, 8, 12, 16, 24, 32 };

    /// <summary>The "×8" voices badge of a channel row; on the studio console a click opens the voice-count menu.</summary>
    FrameworkElement VoicesBadge(int index, int poly)
    {
        if (!Console.FlexibleChannels)
            return new TextBlock { Text = "×" + poly, Foreground = Sky, FontSize = 11, Margin = new Thickness(4, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = $"Polyphonic track: up to {poly} notes at once (chords)" };
        var badge = new TextBlock
        {
            Text = "×" + poly, Foreground = poly == 8 ? Sky : Gold, FontSize = 11, Margin = new Thickness(4, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center,
            Cursor = System.Windows.Input.Cursors.Hand, Background = Brushes.Transparent,
            ToolTip = $"Voices: this track plays up to {poly} notes at once. Click to change (1..32)",
        };
        badge.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            var menu = new ContextMenu { PlacementTarget = badge };
            foreach (int v in VoiceChoices)
            {
                int value = v;
                var item = new MenuItem { Header = v == 1 ? "1 voice (one note at a time)" : v == 8 ? "8 voices (usual)" : $"{v} voices", IsChecked = v == poly };
                item.Click += (_, _) => SetTrackVoices(index, value);
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        };
        return badge;
    }

    public void SetTrackVoices(int index, int voices) => Try(() =>
    {
        if (index < 0 || index >= Song.Channels.Count) return;
        TrackOps.SetPolyphony(Song, Console, index, voices);
        SongEdited($"set {Song.Channels[index].Name} to {voices} voices");
        ShowStatus($"{Song.Channels[index].Name.ToUpperInvariant()} · {voices} VOICES");
    });

    /// <summary>Row under the channel list: "+ TRACK" on the studio console.</summary>
    void AddTrackRow()
    {
        if (!Console.FlexibleChannels) return;
        bool full = Song.Channels.Count >= Console.MaxChannels;
        var add = new Button
        {
            Content = "+ TRACK", Padding = new Thickness(6, 4, 5, 3), Margin = new Thickness(0, 2, 4, 6), HorizontalAlignment = HorizontalAlignment.Left, Focusable = false, IsEnabled = !full,
            ToolTip = full ? $"The studio console plays at most {Console.MaxChannels} tracks" : $"Add a track ({Song.Channels.Count} of {Console.MaxChannels}). Every track plays every instrument",
        };
        add.Click += (_, _) => AddTrack();
        ChannelPanel.Children.Add(add);
    }

    public void AddTrack(string? name = null) => Try(() =>
    {
        int index = TrackOps.Add(Song, Console, name);
        SongEdited("add track " + Song.Channels[index].Name);
        SelectChannel(index);
        if (index < _channelRows.Count) _channelRows[index].BringIntoView();
        ShowStatus($"TRACK ADDED · {Song.Channels.Count} OF {Console.MaxChannels}");
    });

    /// <summary>Small × on an added track: remove it (asks first when it has notes).</summary>
    Button RemoveTrackButton(int index)
    {
        var b = new Button { Content = "X", Padding = new Thickness(5, 2, 4, 1), Margin = new Thickness(3, 0, 0, 0), MinWidth = 22, Focusable = false, Opacity = 0.7, ToolTip = "Remove this added track and its notes (Ctrl+Z brings it back)" };
        DockPanel.SetDock(b, Dock.Right);
        b.Click += (_, e) => { e.Handled = true; RemoveTrack(index, true); };
        return b;
    }

    public void RemoveTrack(int index, bool ask) => Try(() =>
    {
        if (index < 0 || index >= Song.Channels.Count) return;
        var ch = Song.Channels[index];
        if (ask && ch.Notes.Count > 0 &&
            MessageBox.Show(this, $"Remove the track '{ch.Name}' with its {ch.Notes.Count} notes?\n\nCtrl+Z brings it back.", "ChipTune Studio", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        TrackOps.Remove(Song, Console, index);
        TrackRemoved(index);
        SongEdited("remove track " + ch.Name);
        ShowStatus("TRACK REMOVED · " + ch.Name.ToUpperInvariant());
    });

    /// <summary>Keep the window's per-channel state in step after the channel at <paramref name="index"/> was removed.</summary>
    public void TrackRemoved(int index)
    {
        var solo = _solo.Where(i => i != index).Select(i => i > index ? i - 1 : i).ToList();
        _solo.Clear();
        foreach (int i in solo) _solo.Add(i);
        if (_selectedChannel > index || _selectedChannel >= Song.Channels.Count) _selectedChannel = Math.Max(0, _selectedChannel - 1);
        Roll.SelectedChannel = _selectedChannel;
    }
}
