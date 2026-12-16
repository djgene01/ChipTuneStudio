#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property CustomAfterMicrosoftCommonTargets=$(MSBuildProjectDirectory)/Roll.targets
#:project ../../src/ChipTuneStudio.Core/ChipTuneStudio.Core.csproj

// Windows: dotnet run --file tests/Roll/RollTests.cs -c RollTest --no-cache
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ChipTuneStudio.App;
using ChipTuneStudio.Core;
using static ChipTuneStudio.App.PianoRoll;

static class RollTests
{
    [STAThread]
    static void Main()
    {
        Geometry();
        ActiveChannel();
        Nudge();
        Click();
        Drag();
        Rendering();
        Console.WriteLine("Piano roll checks passed.");
    }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static PianoRoll Make(params Note[] notes)
    {
        var roll = new PianoRoll
        {
            Song = new Song { Channels = [new Channel { Notes = [.. notes] }, new Channel()] },
            ScaleMask = [true, false, true, false, true, true, false, true, false, true, false, true]
        };
        roll.Refresh();
        return roll;
    }

    static void Geometry()
    {
        var roll = Make();
        var full = RulerH + (MaxPitch - MinPitch + 1) * roll.RowH;
        Check(roll.Height == full, "Highlighting alone must not fold");
        Check(!roll.FoldScale, "FoldScale should default to false");
        roll.FoldScale = true;
        Check(roll.Height == RulerH + 57 * roll.RowH, "Folded C major extent");
        Check(roll.YOf(60) - roll.YOf(62) == roll.RowH, "C and D should be neighbors");
        roll.SetZoom(20, 17);
        for (int p = MinPitch; p <= MaxPitch; p++)
            if (roll.ScaleMask![p % 12])
                Check(roll.PitchAtY(roll.PitchY(p) + roll.RowH / 2) == p, $"Round trip {p}");
        roll.ScaleMask = [false, true, false, false, false, false, false, false, false, false, false, false];
        Check(roll.PitchAtY(-1) == 97 && roll.PitchAtY(roll.Height) == 13, "Clamp to actual scale bounds");
        roll.ScaleMask = null;
        Check(roll.Height == RulerH + 97 * roll.RowH, "Null mask restores all rows");
    }

    static RenderTargetBitmap Render(PianoRoll roll)
    {
        var size = new Size(roll.Width, roll.Height);
        roll.Measure(size);
        roll.Arrange(new Rect(size));
        roll.UpdateLayout();
        var image = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        image.Render(roll);
        return image;
    }

    static Color Pixel(RenderTargetBitmap image, double x, double y)
    {
        var b = new byte[4];
        image.CopyPixels(new Int32Rect((int)x, (int)y, 1, 1), b, 4, 0);
        return Color.FromArgb(b[3], b[2], b[1], b[0]);
    }

    static void Rendering()
    {
        foreach (var theme in new[] { UiMode.Retro, UiMode.Daw })
        {
            UiTheme.Apply(theme, save: false);
            var roll = Make(new Note { Pitch = 64, Step = 5, Length = 6 });
            roll.FoldScale = true;
            roll.SelectAll();
            roll.Song!.Channels[1].Notes.Add(new Note { Pitch = 61, Step = 1, Length = 2 });
            roll.Song.Channels[1].Notes.Add(new Note { Pitch = 62, Step = 5, Length = 2 });
            var image = Render(roll);
            Color At(double step, int pitch) => Pixel(image, roll.XOf(step), roll.PitchY(pitch) + 6);
            Check(At(1.5, 60) == At(3.5, 60) && At(1.5, 62) == At(3.5, 62), "No hidden ghost projected onto neighbor");
            Check(At(5.5, 62) != At(3.5, 62), "Visible ghost preserved");
            Check(At(4, 60).G > At(3, 60).G && At(16, 60).G > At(4, 60).G, "Step, beat and bar contrast");
            double end = roll.XOf(11), y = roll.PitchY(64) + 6;
            Check(Enumerable.Range(2, 5).Any(dx => Pixel(image, end - dx, y).R < 150), "Contrasting selected resize grip");
        }
    }

    static void Click()
    {
        var note = new Note { Step = 4, Pitch = 62, Length = 3 };
        var roll = Make(note);
        roll.FoldScale = true;
        var pt = new Point(roll.XOf(5), roll.PitchY(62) + 4);
        var heard = new List<Note>();
        int edits = 0;
        roll.Audition += heard.Add;
        roll.Edited += _ => edits++;
        roll.DragTo(pt);
        Check(roll.HoverPitch == 62 && roll.HoverZone == "note", "Folded hover");
        foreach (int count in new[] { 1, 2 })
        {
            roll.Press(pt, clicks: count);
            roll.FinishDrag();
            Check(roll.SelectedNotes().SingleOrDefault() == note && edits == 0, "Repeated Draw clicks must not delete");
            Check(heard.Count == count && heard.Last() == note, "Existing note previews exactly once per click");
        }
        roll.Tool = RollTool.Erase;
        roll.Press(pt);
        roll.FinishDrag();
        Check(edits == 1 && roll.Song!.Channels[0].Notes.Count == 0, "Explicit eraser remains available");
    }

    static void Drag()
    {
        var c = new Note { Step = 2, Pitch = 60, Length = 2 };
        var e = new Note { Step = 6, Pitch = 64, Length = 2 };
        var roll = Make(c, e);
        roll.FoldScale = true;
        Point At(double step, int pitch) => new(roll.XOf(step), roll.PitchY(pitch) + 5);
        int key = -1;
        roll.KeyPressed += p => key = p;
        roll.Press(new Point(10, At(0, 62).Y));
        Check(key == 62, "Folded keyboard audition");
        roll.Tool = RollTool.Select;
        roll.Press(At(9, 64));
        roll.DragTo(At(3, 60));
        roll.FinishDrag();
        Check(roll.SelectedNotes().SequenceEqual([c, e]), "Reverse band includes a note tail");
        roll.Press(At(2, 60));
        roll.DragTo(At(4, 62));
        Check(c.Pitch == 62 && e.Pitch == 65 && e.Step == 8, "Drag a scale interval as a block");
        roll.DragTo(At(5, 64));
        roll.FinishDrag();
        Check(c.Pitch == 64 && e.Pitch == 67 && c.Step == 5, "Measure from original rows");
        roll.Press(At(6.9, 64));
        roll.DragTo(At(7.9, 64));
        roll.FinishDrag();
        Check(c.Length == 3 && e.Length == 3, "Resize selection from the grip");
        roll.Press(At(5, 64), ModifierKeys.Control);
        roll.DragTo(At(15, 65));
        roll.FinishDrag();
        Check(roll.Song!.Channels[0].Notes.Count == 4 && roll.SelectedNotes().First().Pitch == 65, "Ctrl+drag copies");
        roll.Tool = RollTool.Draw;
        roll.Press(At(30, 69));
        roll.FinishDrag();
        Check(roll.SelectedNotes().Single().Pitch == 69, "Draw on a folded row");
    }

    static void Nudge()
    {
        var c = new Note { Pitch = 60 };
        var e = new Note { Step = 4, Pitch = 64 };
        var roll = Make(c, e);
        roll.FoldScale = true;
        roll.SelectAll();
        Check(roll.MoveSelection(1, 1) && c.Pitch == 62 && e.Pitch == 65 && c.Step == 1,
            "Up moves each note one scale row, not a fixed number of semitones");
        Check(roll.MoveSelection(0, -1) && c.Pitch == 60 && e.Pitch == 64, "Reversible scale nudge");
        Check(roll.MoveSelection(0, 12) && c.Pitch == 72 && e.Pitch == 76, "Preserve octave command");
        roll.FoldScale = false;
        Check(roll.MoveSelection(0, 1) && c.Pitch == 73 && e.Pitch == 77, "Chromatic nudge");
        roll = Make(new Note { Pitch = 105 }, new Note { Step = 2, Pitch = 108 });
        roll.FoldScale = true;
        roll.SelectAll();
        Check(!roll.MoveSelection(0, 1), "Block stops as a whole at the keyboard edge");
    }

    static void ActiveChannel()
    {
        var note = new Note { Pitch = 61 };
        var roll = Make(note);
        roll.FoldScale = true;
        Check(roll.PitchAtY(roll.PitchY(61)) == 61, "Never hide an existing accidental");
        roll.SelectedChannel = 1;
        Check(roll.Height == RulerH + 57 * roll.RowH, "Ghost accidentals do not unfold");
        roll.InsertNote(new Note { Pitch = 63 });
        Check(roll.PitchAtY(roll.PitchY(63)) == 63, "Show newly recorded accidental");
        roll.SelectAll();
        roll.DeleteSelection();
        Check(roll.Height == RulerH + 57 * roll.RowH, "Refold after deletion");
        roll.SelectedChannel = 0;
        Check(roll.PitchAtY(roll.PitchY(61)) == 61, "Recheck notes when switching back");
        roll.Song = Make().Song;
        Check(roll.Height == RulerH + 57 * roll.RowH, "Recheck after undo/load");
    }
}