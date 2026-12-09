using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ChipTuneStudio.App.Mcp;
using ChipTuneStudio.Core;
using ChipTuneStudio.Core.GameMusic;

namespace ChipTuneStudio.App;

// OPEN of a game music file (NSF, SPC, VGM / VGZ): a small dialog picks the song inside the file and the console,
// then the file is played in the emulators and its notes, tempo and loop open as a new song.
public partial class MainWindow
{
    void OpenGameMusic(string path)
    {
        var info = GameMusicImport.Probe(File.ReadAllBytes(path));
        var options = AskGameMusicOptions(info, Path.GetFileName(path));
        if (options == null) return;
        var (song, report, repairs) = StudioTools.LoadGameMusic(path, options);
        var placed = report.Placement;
        if (placed == null || placed.NotesImported == 0)
            throw new InvalidDataException("No notes were found in this file." + (report.Warnings.Count > 0 ? "\n\n- " + string.Join("\n- ", report.Warnings) : ""));
        LoadSong(song, null, dirty: true);
        var c = CultureInfo.InvariantCulture;
        ShowStatus(string.Create(c, $"{report.Format} IMPORTED · {placed.NotesImported} NOTES · {report.Bpm:0.#} BPM"));

        var lines = new List<string>
        {
            string.Create(c, $"Tempo: {report.Bpm:0.#} bpm") + (report.FramesPerRow is double f ? string.Create(c, $" (speed {f:0.##}: frames per row)") : "") +
                string.Create(c, $", {report.TempoFit:P0} of the notes sit on the beat grid."),
            report.LoopBars is double lb ? string.Create(c, $"The music loops after {lb:0.##} bars; one pass was kept.") : "No loop was found: everything played was kept.",
            string.Join(", ", report.Channels.Where(x => x.Notes > 0).Select(x => $"{x.Name}: {x.Notes}")),
        };
        lines.AddRange(report.Warnings.Concat(placed.Warnings).Take(6));
        lines.AddRange(repairs.Take(3));
        string title = report.Title.Length > 0 ? report.Title : report.Game.Length > 0 ? report.Game : Path.GetFileName(path);
        MessageBox.Show(this,
            $"Imported \"{title}\" ({report.Format}, {report.Chips}) for {Consoles.Find(report.Console)?.Name ?? report.Console}: {placed.NotesImported} notes.\n\n- " + string.Join("\n- ", lines) +
            "\n\nArpeggios show up as fast runs of short notes and slides as steps; drum sounds are guessed, so swap them by ear.",
            "ChipTune Studio", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>Song number (multi-song NSF), console and loop choice. Null = cancelled.</summary>
    GameMusicOptions? AskGameMusicOptions(GameMusicInfo info, string fileName)
    {
        var panel = new StackPanel { Margin = new Thickness(14) };
        string title = info.Title.Length > 0 ? info.Title : info.Game.Length > 0 ? info.Game : fileName;
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
            Text = $"{title}{(info.Game.Length > 0 && info.Game != title ? " - " + info.Game : "")}{(info.Artist.Length > 0 ? "\nby " + info.Artist : "")}\n{info.Format} file" +
                   (info.Tracks > 1 ? $", {info.Tracks} songs" : "") + ". The file is played in an emulator and its notes, speed and tempo are worked out.",
        });

        ComboBox? track = null;
        if (info.Tracks > 1)
        {
            panel.Children.Add(new TextBlock { Text = "Song:" });
            track = new ComboBox { Margin = new Thickness(0, 2, 0, 10) };
            for (int i = 1; i <= info.Tracks; i++) track.Items.Add($"Song {i}{(i == info.DefaultTrack ? " (start song)" : "")}");
            track.SelectedIndex = info.DefaultTrack - 1;
            panel.Children.Add(track);
        }

        panel.Children.Add(new TextBlock { Text = "Open it for:" });
        var console = new ComboBox { Margin = new Thickness(0, 2, 0, 10) };
        var native = Consoles.Find(info.Console);
        var ids = new List<string>();
        void AddChoice(string id, string label) { if (!ids.Contains(id)) { ids.Add(id); console.Items.Add(label); } }
        if (native != null) AddChoice(native.Id, $"{native.Name} - the original chip, channel for channel");
        AddChoice(Consoles.StudioId, "Chip Studio (polyphonic) - every channel on its own synth track, for a remix");
        foreach (var con in Consoles.All) AddChoice(con.Id, con.Name);
        console.SelectedIndex = 0;
        panel.Children.Add(console);

        var onePass = new CheckBox { Content = "Keep one pass of a looping song", IsChecked = true, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(onePass);

        var ok = new Button { Content = "Import", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 4, 10, 4) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, Padding = new Thickness(10, 4, 10, 4) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        var win = new Window
        {
            Title = "Import game music", Owner = this, Width = 480, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel, ShowInTaskbar = false,
        };
        ok.Click += (_, _) => win.DialogResult = true;
        if (win.ShowDialog() != true) return null;
        return new GameMusicOptions
        {
            Track = track != null ? track.SelectedIndex + 1 : 0,
            ConsoleId = ids[Math.Max(0, console.SelectedIndex)],
            CutLoop = onePass.IsChecked == true,
        };
    }
}
