using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ChipTuneStudio.App;
using ChipTuneStudio.Core;

// Exercise the real WPF editor without starting the application's network services.
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        UiTheme.Apply(UiMode.Retro, save: false);
        var window = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = -10000 };
        window.Show();
        void Pump() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
        void Capture(string name)
        {
            Pump();
            if (args.Length == 0) return;
            var view = (FrameworkElement)window.Content;
            var image = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            image.Render(view);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            Directory.CreateDirectory(args[0]);
            using var file = File.Create(Path.Combine(args[0], name + ".png"));
            png.Save(file);
        }
        try
        {
            Capture("retro");
            var song = window.Song;
            Check(song.Loop && song.LengthSteps == song.StepsPerBeat * 8, "Two-bar starter");
            Check(song.Channels.First().Notes.Count == 0 && song.Channels.Any(c => c.Notes.Count > 0), "Empty melody with playable drums");
            Check(Renderer.Render(song, window.Console, 0, -1, 0).Any(s => Math.Abs(s) > 0.001), "Audible beat");
            T Control<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
            var roll = Control<PianoRoll>("Roll");
            roll.Marker = 7;
            Check(window.LoopExportRange == (7, song.LengthSteps), "Loop export starts at the marker without a range");
            roll.LoopFrom = 4; roll.LoopTo = 16;
            Check(window.LoopExportRange == (4, 16), "Explicit loop overrides the marker for export");
            roll.Marker = roll.LoopFrom = roll.LoopTo = 0;
            void Click(string name)
            {
                Control<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump();
            }
            Check(!Control<FrameworkElement>("InstrumentPanel").IsVisible, "Sound details start closed");
            Click("RightToggle");
            Check(Control<FrameworkElement>("InstrumentPanel").IsVisible, "Sounds expands");
            Capture("sounds");
            Click("RightToggle");
            Click("RemoveBeatButton");
            Check(window.Song.Channels.All(c => c.Notes.Count == 0), "Remove starter beat");
            Click("UndoButton");
            Check(window.Song.Channels.Any(c => c.Notes.Count > 0), "Undo beat removal");
            Check(Control<Button>("RemoveBeatButton").IsVisible, "Undo restores the starter action");
            Click("RedoButton");
            var replacement = new Note { Step = 0, Pitch = 60, Length = 2, Volume = 13 };
            window.Song.Channels[4].Notes.Add(replacement);
            window.SongEdited("replacement kick");
            bool removed = !Control<Button>("RemoveBeatButton").IsVisible;
            Click("RemoveBeatButton");
            Check(removed && window.Song.Channels[4].Notes.Contains(replacement), "Removing the starter is a one-time action, not a match on replacement hits");
            window.Width = 980; window.Height = 560;
            Capture("compact");
            foreach (var key in new[] { "PlayButton", "BpmBox", "LoopLengthButton", "UndoButton", "RedoButton", "ExportButton" })
            {
                var item = Control<FrameworkElement>(key);
                var bounds = item.TransformToAncestor(window).TransformBounds(new Rect(item.RenderSize));
                Check(item.IsVisible && bounds.Right <= window.ActualWidth && bounds.Left >= 0, key + " fits");
            }
            Check(roll.FoldScale && roll.ScaleMask != null, "Starter uses the scale grid");
            Click("FoldButton");
            Check(!roll.FoldScale, "All notes toggle");
            Check(Control<ComboBox>("NoteLenBox").Text.Contains("1/8"), "Musical note length");
            var existing = window.Console.CreateSong();
            existing.LengthSteps = 64;
            existing.Channels[0].Notes.Add(new Note { Step = 50, Length = 3, Pitch = 61 });
            window.LoadSong(existing, null);
            Pump();
            Check(!roll.FoldScale && !Control<Button>("RemoveBeatButton").IsVisible, "Opening a project clears starter guidance");
            Click("LoopLengthButton");
            var menu = Control<Button>("LoopLengthButton").ContextMenu!;
            menu.Items.OfType<MenuItem>().First(i => i.Header.ToString() == "2 bars").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
            Pump();
            Check(roll.HasLoop && roll.LoopTo == 32 && roll.LoopFrom == 0 && window.Song.LengthSteps == 64 && window.Song.Channels[0].Notes.Single().Step == 50, "Shortening a loop keeps the rest of the song");
            Check(Control<Button>("ExportButton").Content.ToString() == "Export Loop", "Range export is the primary action");
            var scroll = Control<ScrollViewer>("RollScroll");
            double top = roll.YOf(61) - scroll.VerticalOffset;
            Check(top >= PianoRoll.RulerH && top < scroll.ViewportHeight, "Existing melody stays in view after opening");
            UiTheme.Apply(UiMode.Daw, save: false);
            Capture("studio");
            Check(Control<FrameworkElement>("DawHeader").IsVisible && Control<Button>("RightToggle").IsVisible, "Dark studio shares the editor");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { window.StopPlayback(); app.Shutdown(); }
    }
}
