using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ChipTuneStudio.App.Mcp;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;
using NAudio.Midi;

namespace ChipTuneStudio.App;

// MIDI: opening .mid files, and a MIDI keyboard (MIDI IN) that auditions notes on the selected channel and - with REC
// on - step-records them at the edit cursor of the piano roll.
public partial class MainWindow
{
    MidiIn? _midiIn;
    string? _midiDevice;
    bool _recording, _recordedSinceRelease;
    readonly HashSet<int> _heldKeys = new();

    // ------------------------------------------------------------------ MIDI files

    static bool IsMidiPath(string path) => path.EndsWith(".mid", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".midi", StringComparison.OrdinalIgnoreCase);

    /// <summary>OPEN of a .mid file: import it for the console selected in the CONSOLE box and show what happened.</summary>
    void OpenMidi(string path)
    {
        var con = ConsoleBox.SelectedItem as ConsoleTemplate ?? Console;
        var (song, report, repairs) = StudioTools.LoadMidi(path, new MidiImportOptions { ConsoleId = con.Id });
        if (report.NotesImported == 0)
            throw new InvalidDataException("Nothing could be imported from this MIDI file." + (report.Warnings.Count > 0 ? "\n\n- " + string.Join("\n- ", report.Warnings) : ""));
        LoadSong(song, null, dirty: true);
        bool lossy = report.NotesDropped > 0 || report.Warnings.Count > 0 || repairs.Count > 0;
        ShowStatus($"MIDI IMPORTED · {report.NotesImported} OF {report.NotesInFile} NOTES", lossy);
        if (!lossy) return;
        var lines = new List<string>();
        foreach (var p in report.Parts.Where(p => p.Channel == null || p.Dropped > 0).Take(10))
            lines.Add($"Track {p.Track}{(p.TrackName.Length > 0 ? $" \"{p.TrackName}\"" : "")}, MIDI channel {p.MidiChannel}: " +
                      (p.Channel == null ? $"left out ({p.Notes} notes{(p.Note != null ? ", " + p.Note : "")})" : $"{p.Dropped} of {p.Notes} notes dropped on {p.Channel}{(p.Note != null ? " (" + p.Note + ")" : "")}"));
        lines.AddRange(report.Warnings.Take(6));
        lines.AddRange(repairs.Take(4));
        MessageBox.Show(this,
            $"Imported {report.NotesImported} of {report.NotesInFile} notes for {con.Name} ({report.Bpm:0.#} bpm, {report.StepsPerBeat} steps per beat).\n\n- " + string.Join("\n- ", lines) +
            "\n\nTo choose which parts are kept, pick another console in the CONSOLE box before opening, or ask Claude (import_midi with tracks / channels).",
            "ChipTune Studio", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ------------------------------------------------------------------ MIDI keyboard

    /// <summary>Names of the MIDI input devices Windows reports right now.</summary>
    static List<string> MidiInputs()
    {
        var names = new List<string>();
        try
        {
            for (int i = 0; i < MidiIn.NumberOfDevices; i++) names.Add(MidiIn.DeviceInfo(i).ProductName);
        }
        catch (Exception) { /* no MIDI service: no devices */ }
        return names;
    }

    void MidiIn_Click(object sender, RoutedEventArgs e)
    {
        var names = MidiInputs();
        if (names.Count == 0 && _midiIn == null)
        {
            ShowStatus("NO MIDI INPUT DEVICE FOUND", true);
            return;
        }
        var menu = new ContextMenu { PlacementTarget = MidiInButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var off = new MenuItem { Header = "Off", IsChecked = _midiIn == null };
        off.Click += (_, _) => { CloseMidiIn(); ShowStatus("MIDI IN OFF"); };
        menu.Items.Add(off);
        for (int i = 0; i < names.Count; i++)
        {
            int device = i;
            string name = names[i];
            var item = new MenuItem { Header = name, IsChecked = _midiIn != null && _midiDevice == name };
            item.Click += (_, _) => OpenMidiIn(device, name);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    void OpenMidiIn(int device, string name)
    {
        CloseMidiIn();
        try
        {
            var input = new MidiIn(device);
            input.MessageReceived += MidiMessage;
            input.ErrorReceived += (_, _) => Dispatcher.BeginInvoke(() => ShowStatus("MIDI IN: THE DEVICE SENT A DAMAGED MESSAGE", true));
            input.Start();
            _midiIn = input;
            _midiDevice = name;
            ShowStatus("MIDI IN: " + name.ToUpperInvariant());
        }
        catch (Exception ex)
        {
            // typically MMSYSERR_ALLOCATED: another program has the device open
            ShowStatus("MIDI IN FAILED: " + ex.Message.ToUpperInvariant(), true);
        }
        UpdateMidiButtons();
    }

    void CloseMidiIn()
    {
        var input = _midiIn;
        _midiIn = null;
        _midiDevice = null;
        _heldKeys.Clear();
        if (input != null)
        {
            try { input.MessageReceived -= MidiMessage; input.Stop(); } catch (Exception) { }
            try { input.Dispose(); } catch (Exception) { }
        }
        UpdateMidiButtons();
    }

    /// <summary>Called on the MIDI driver's thread.</summary>
    void MidiMessage(object? sender, MidiInMessageEventArgs e)
    {
        int status = e.RawMessage & 0xF0, note = (e.RawMessage >> 8) & 0x7F, velocity = (e.RawMessage >> 16) & 0x7F;
        if (status == 0x90 && velocity > 0) Dispatcher.BeginInvoke(() => MidiKey(note, velocity));
        else if (status == 0x80 || status == 0x90) Dispatcher.BeginInvoke(() => MidiKey(note, 0));
    }

    void UpdateMidiButtons()
    {
        MidiInButton.Foreground = _midiIn != null ? Gold : Brushes.White;
        MidiInButton.ToolTip = _midiIn != null
            ? $"MIDI keyboard: {_midiDevice}. Keys play the selected channel's instrument; with REC on they are written at the cursor. Click to change."
            : "Connect a MIDI keyboard: keys play the selected channel's instrument; with REC on they are written into the piano roll";
        RecButton.Foreground = _recording ? Brushes.OrangeRed : Brushes.White;
        RecButton.Content = _recording ? "REC ON" : "REC";
    }

    void Rec_Click(object sender, RoutedEventArgs e) => SetRecording(!_recording);

    /// <summary>Step record on / off: shows the edit cursor in the piano roll.</summary>
    public void SetRecording(bool on, int? cursor = null)
    {
        _recording = on;
        _recordedSinceRelease = false;
        _heldKeys.Clear();
        Roll.CursorMode = on;
        if (cursor is int c) Roll.CursorStep = c;
        Roll.CursorStep = Math.Clamp(Roll.CursorStep, 0, Math.Max(0, Song.LengthSteps - 1));
        Roll.InvalidateVisual();
        UpdateMidiButtons();
        if (on)
        {
            ShowView(false);
            ShowCursor();
            ShowStatus(_midiIn == null ? "STEP RECORD ON · NO KEYBOARD YET" : "STEP RECORD ON");
        }
        else ShowStatus("STEP RECORD OFF");
    }

    /// <summary>Current step of the record cursor (for tools and tests).</summary>
    public int RecordCursor => Roll.CursorStep;

    void ShowCursor()
    {
        double x = Roll.XOf(Roll.CursorStep), left = RollScroll.HorizontalOffset, width = RollScroll.ViewportWidth;
        if (x < left + PianoRoll.Gutter || x > left + width - 4 * Roll.StepW)
            RollScroll.ScrollToHorizontalOffset(Math.Max(0, x - width / 3));
    }

    void MoveCursor(int step)
    {
        Roll.CursorStep = Math.Clamp(step, 0, Math.Max(0, Song.LengthSteps - 1));
        Roll.InvalidateVisual();
        ShowCursor();
    }

    /// <summary>Arrow keys move the record cursor by one note length, Home goes to the start, Backspace steps back and clears that step.</summary>
    void RecordKeyDown(object sender, KeyEventArgs e)
    {
        if (!_recording || _scriptVisible || Keyboard.FocusedElement is TextBox or ComboBox) return;
        int len = Math.Max(1, Roll.DefaultLength);
        switch (e.Key)
        {
            case Key.Right: MoveCursor(Roll.CursorStep + len); break;
            case Key.Left: MoveCursor(Roll.CursorStep - len); break;
            case Key.Home: MoveCursor(0); break;
            case Key.Back:
            {
                int to = Math.Max(0, Roll.CursorStep - len);
                var ch = Song.Channels[_selectedChannel];
                if (ch.Notes.RemoveAll(n => n.Step >= to && n.Step < to + len) > 0) SongEdited("step back");
                MoveCursor(to);
                break;
            }
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>
    /// One key of the MIDI keyboard (UI thread). velocity 0 = key released. A key down auditions the note on the selected
    /// channel; with REC on it is also written at the cursor (keys held together form a chord on polyphonic channels),
    /// and when every key is up again the cursor moves on by the note length.
    /// </summary>
    public void MidiKey(int note, int velocity)
    {
        if (_selectedChannel < 0 || _selectedChannel >= Song.Channels.Count || _selectedChannel >= Console.ChannelCount(Song)) return;
        if (velocity <= 0)
        {
            _heldKeys.Remove(note);
            if (_heldKeys.Count == 0 && _recording && _recordedSinceRelease)
            {
                _recordedSinceRelease = false;
                int next = Roll.CursorStep + Math.Max(1, Roll.DefaultLength);
                if (next >= Song.LengthSteps && Song.LengthSteps < SongValidator.MaxSteps)
                {
                    // keep recording past the end: add a bar
                    Song.LengthSteps = Math.Min(SongValidator.MaxSteps, Song.LengthSteps + Math.Max(1, Song.StepsPerBeat) * 4);
                    SongEdited("add a bar");
                }
                MoveCursor(next);
            }
            return;
        }

        var spec = Console.SpecOf(Song, _selectedChannel);
        int pitch = Math.Clamp(note, 0, 127);
        if (spec.MaxNote - spec.MinNote >= 11)
        {
            while (pitch < spec.MinNote) pitch += 12;
            while (pitch > spec.MaxNote) pitch -= 12;
        }
        pitch = Math.Clamp(pitch, spec.MinNote, spec.MaxNote);
        int volume = Math.Clamp((int)Math.Round(velocity * 15 / 127.0), 1, 15);
        _heldKeys.Add(note);

        if (_recording)
        {
            int step = Math.Clamp(Roll.CursorStep, 0, Math.Max(0, Song.LengthSteps - 1));
            var n = new Note { Step = step, Pitch = pitch, Length = Math.Max(1, Roll.DefaultLength), Volume = volume };
            if (Console.SupportsSynthFeatures) n.Velocity = Math.Clamp(velocity, 1, 127);
            Roll.InsertNote(n, "record note");
            _recordedSinceRelease = true;
        }
        if (!_audio.IsPlaying)
            Try(() => _audio.Audition(Song, Console, _selectedChannel, pitch, Song.Channels[_selectedChannel].Instrument, volume));
    }
}
