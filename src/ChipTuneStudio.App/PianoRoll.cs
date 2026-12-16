using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App;

public enum RollTool { Draw, Select, Erase }

/// <summary>
/// Piano-roll editor. Tools: DRAW (click adds a note, dragging sets its length), SELECT (rubber band), ERASE. In every
/// non-erase tool clicking a note previews it, dragging moves it, the right edge resizes it, Ctrl+drag copies and Shift+click
/// toggles selection. Double-click deletes only in Select. The ruler sets the play start (click) and loop range (drag); the
/// keys on the left audition. Only the visible part is drawn (<see cref="View"/>), so long songs stay fast; the key
/// column and the ruler stay in place while the notes scroll.
/// The editing rules themselves live in ChipTuneStudio.Core.NoteEdit; every finished edit raises <see cref="Edited"/>
/// with a label for the undo history.
/// </summary>
public sealed class PianoRoll : FrameworkElement
{
    public const double Gutter = 46, RulerH = 18, DefaultStepW = 18, DefaultRowH = 13;
    public const double MinStepW = 2, MaxStepW = 48, MinRowH = 6, MaxRowH = 26;
    public const int MinPitch = 12, MaxPitch = 108;

    public static readonly Color[] ChannelColors =
    {
        Color.FromRgb(0xFF, 0x6B, 0x6B), Color.FromRgb(0xFF, 0xC1, 0x45), Color.FromRgb(0x5C, 0xD6, 0x8A), Color.FromRgb(0x4D, 0xB8, 0xFF),
        Color.FromRgb(0xC0, 0x8B, 0xFF), Color.FromRgb(0xFF, 0x8F, 0xD0), Color.FromRgb(0x4F, 0xE0, 0xD0), Color.FromRgb(0xE8, 0xE0, 0x6A),
        Color.FromRgb(0xFF, 0x9A, 0x5C), Color.FromRgb(0x9A, 0xB0, 0xFF), Color.FromRgb(0xB8, 0xF0, 0x70), Color.FromRgb(0xF0, 0xA8, 0xF8),
    };

    static readonly Brush Bg = Frozen(Color.FromRgb(0x0C, 0x0C, 0x30));
    static readonly Brush BlackRow = Frozen(Color.FromRgb(0x06, 0x06, 0x20));
    static readonly Brush OutOfRange = Frozen(Color.FromArgb(0x90, 0x02, 0x02, 0x10));
    static readonly Brush BeyondEnd = Frozen(Color.FromArgb(0xA0, 0x02, 0x02, 0x10));
    static readonly Brush ScaleRow = Frozen(Color.FromArgb(0x16, 0x78, 0xE0, 0xF8));
    static readonly Brush ScaleRoot = Frozen(Color.FromArgb(0x30, 0xF8, 0xD8, 0x30));
    static readonly Brush HoverRow = Frozen(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
    static readonly Brush GutterBg = Frozen(Color.FromRgb(0xE8, 0xEC, 0xFF));
    static readonly Brush GutterBlack = Frozen(Color.FromRgb(0x10, 0x10, 0x30));
    static readonly Brush GutterHover = Frozen(Color.FromRgb(0xF8, 0xD8, 0x30));
    static readonly Brush GutterDim = Frozen(Color.FromArgb(0x70, 0x30, 0x34, 0x60));
    static readonly Brush LabelBrush = Frozen(Color.FromRgb(0x20, 0x28, 0x80));
    static readonly Brush NoteText = Frozen(Color.FromRgb(0x08, 0x08, 0x28));
    static readonly Brush Outline = Frozen(Color.FromRgb(0x04, 0x04, 0x18));
    static readonly Brush Highlight = Frozen(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF));
    static readonly Brush Lowlight = Frozen(Color.FromArgb(0x70, 0x00, 0x00, 0x20));
    static readonly Brush SelFill = Frozen(Color.FromRgb(0xFF, 0xF4, 0xB0));
    static readonly Brush SelOutline = Frozen(Color.FromRgb(0xF8, 0xD8, 0x30));
    static readonly Brush BandFill = Frozen(Color.FromArgb(0x30, 0x78, 0xE0, 0xF8));
    static readonly Brush RulerBg = Frozen(Color.FromRgb(0x14, 0x1E, 0x78));
    static readonly Brush RulerText = Frozen(Color.FromRgb(0xD8, 0xE0, 0xFF));
    static readonly Brush LoopFill = Frozen(Color.FromArgb(0x22, 0x7C, 0xF0, 0x9C));
    static readonly Brush LoopBar = Frozen(Color.FromRgb(0x7C, 0xF0, 0x9C));
    static readonly Brush MarkerBrush = Frozen(Color.FromRgb(0x78, 0xE0, 0xF8));
    static readonly Brush CursorFill = Frozen(Color.FromArgb(0x38, 0xF8, 0xD8, 0x30));
    static readonly Pen CursorPen = FrozenPen(Color.FromRgb(0xF8, 0xD8, 0x30), 2);
    static readonly Pen MarkerPen = FrozenPen(Color.FromRgb(0x78, 0xE0, 0xF8), 1);
    static readonly Pen BandPen = FrozenPen(Color.FromRgb(0x78, 0xE0, 0xF8), 1);
    static readonly Pen StepPen = FrozenPen(Color.FromRgb(0x16, 0x18, 0x48), 1);
    static readonly Pen BeatPen = FrozenPen(Color.FromRgb(0x28, 0x30, 0x78), 1);
    static readonly Pen BarPen = FrozenPen(Color.FromRgb(0x58, 0x68, 0xD0), 1);
    static readonly Pen RowPen = FrozenPen(Color.FromRgb(0x28, 0x30, 0x78), 1);
    static readonly Pen KeyPen = FrozenPen(Color.FromRgb(0x90, 0x98, 0xC8), 1);
    static readonly Pen RulerTick = FrozenPen(Color.FromRgb(0x98, 0xA8, 0xF8), 1);

    // Calibrated Studio DAW palette (matte charcoal + warm amber + neutral grid)
    static readonly Brush DawBg = Frozen(Color.FromRgb(0x1B, 0x1E, 0x24));
    static readonly Brush DawBlackRow = Frozen(Color.FromRgb(0x14, 0x17, 0x1C));
    static readonly Brush DawOutOfRange = Frozen(Color.FromArgb(0x88, 0x0B, 0x0D, 0x10));
    static readonly Brush DawBeyondEnd = Frozen(Color.FromArgb(0x98, 0x0B, 0x0D, 0x10));
    static readonly Brush DawScaleRow = Frozen(Color.FromArgb(0x14, 0x72, 0xA8, 0xE8));
    static readonly Brush DawScaleRoot = Frozen(Color.FromArgb(0x28, 0xE5, 0x9A, 0x2B));
    static readonly Brush DawHoverRow = Frozen(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
    static readonly Brush DawGutterBg = Frozen(Color.FromRgb(0xD8, 0xDD, 0xE4));
    static readonly Brush DawGutterBlack = Frozen(Color.FromRgb(0x1C, 0x20, 0x27));
    static readonly Brush DawGutterHover = Frozen(Color.FromRgb(0xE5, 0x9A, 0x2B));
    static readonly Brush DawLabelBrush = Frozen(Color.FromRgb(0x32, 0x3A, 0x46));
    static readonly Brush DawNoteText = Frozen(Color.FromRgb(0x10, 0x13, 0x18));
    static readonly Brush DawOutline = Frozen(Color.FromRgb(0x0E, 0x10, 0x14));
    static readonly Brush DawHighlight = Frozen(Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF));
    static readonly Brush DawSelFill = Frozen(Color.FromRgb(0xF6, 0xE3, 0xB8));
    static readonly Brush DawSelOutline = Frozen(Color.FromRgb(0xE5, 0x9A, 0x2B));
    static readonly Brush DawRulerBg = Frozen(Color.FromRgb(0x22, 0x26, 0x2F));
    static readonly Brush DawRulerText = Frozen(Color.FromRgb(0xC8, 0xD0, 0xDC));
    static readonly Brush DawLoopFill = Frozen(Color.FromArgb(0x1C, 0x3C, 0xB8, 0x78));
    static readonly Brush DawLoopBar = Frozen(Color.FromRgb(0x3C, 0xB8, 0x78));
    static readonly Brush DawMarkerBrush = Frozen(Color.FromRgb(0xE5, 0x9A, 0x2B));
    static readonly Pen DawMarkerPen = FrozenPen(Color.FromRgb(0xE5, 0x9A, 0x2B), 1);
    static readonly Pen DawStepPen = FrozenPen(Color.FromRgb(0x23, 0x27, 0x30), 1);
    static readonly Pen DawBeatPen = FrozenPen(Color.FromRgb(0x2E, 0x34, 0x41), 1);
    static readonly Pen DawBarPen = FrozenPen(Color.FromRgb(0x46, 0x4F, 0x62), 1);
    static readonly Pen DawRowPen = FrozenPen(Color.FromRgb(0x2C, 0x32, 0x3E), 1);
    static readonly Pen DawKeyPen = FrozenPen(Color.FromRgb(0x98, 0xA0, 0xAE), 1);
    static readonly Pen DawRulerTick = FrozenPen(Color.FromRgb(0x64, 0x6F, 0x82), 1);
    static readonly Typeface Face = new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    static readonly Brush[] NoteBrushes = ChannelColors.Select(Frozen).ToArray();
    static readonly Brush[] GhostBrushes = ChannelColors.Select(c => Frozen(Color.FromArgb(0x50, c.R, c.G, c.B))).ToArray();

    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static Pen FrozenPen(Color c, double t) { var p = new Pen(Frozen(c), t); p.Freeze(); return p; }

    public PianoRoll()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
    }

    // ------------------------------------------------------------------ model

    Song? _song;
    /// <summary>The song being edited. Replacing it (a load, an undo, a script result) abandons a drag in progress and the selection.</summary>
    public Song? Song
    {
        get => _song;
        set
        {
            if (ReferenceEquals(_song, value)) return;
            CancelDrag(false);
            _song = value;
            _selection.Clear();
            UpdateRows();
            SelectionChanged?.Invoke();
        }
    }

    int _selectedChannel;
    public int SelectedChannel
    {
        get => _selectedChannel;
        set
        {
            if (_selectedChannel == value) return;
            CancelDrag(true);
            _selectedChannel = value;
            UpdateRows();
            if (_selection.Count > 0) { _selection.Clear(); SelectionChanged?.Invoke(); }
        }
    }

    public int DefaultLength { get; set; } = 2;
    /// <summary>The song's console: polyphony and note range of each channel.</summary>
    public ConsoleTemplate? Console { get; set; }

    ChannelSpec? Spec => Console != null && Song != null && SelectedChannel >= 0 && SelectedChannel < Console.ChannelCount(Song) ? Console.SpecOf(Song, SelectedChannel) : null;
    public int Polyphony => Math.Max(1, Spec?.Polyphony ?? 1);
    Channel? Current => Song != null && SelectedChannel >= 0 && SelectedChannel < Song.Channels.Count ? Song.Channels[SelectedChannel] : null;

    // ------------------------------------------------------------------ view state

    public double StepW { get; private set; } = DefaultStepW;
    public double RowH { get; private set; } = DefaultRowH;
    /// <summary>The part of this element that is visible in the scroll viewer (element coordinates).</summary>
    public Rect View { get; set; }
    public RollTool Tool { get; set; } = RollTool.Draw;
    /// <summary>Draw the notes of the other channels faintly behind the selected one.</summary>
    public bool ShowGhosts { get; set; } = true;
    bool[]? _scaleMask;
    bool _foldScale;
    /// <summary>Pitch classes to tint (scale highlight), or null. Index 0 = C.</summary>
    public bool[]? ScaleMask
    {
        get => _scaleMask;
        set { if (FoldScale) CancelDrag(); _scaleMask = value; UpdateRows(); }
    }
    /// <summary>Display just the scale when this won't hide active notes.</summary>
    public bool FoldScale
    {
        get => _foldScale;
        set { if (_foldScale != value) { CancelDrag(); _foldScale = value; UpdateRows(); } }
    }
    public int ScaleRootPitchClass { get; set; }
    /// <summary>When true and ScaleMask is active, drawing a note snaps its pitch to the nearest in-scale note.</summary>
    public bool ScaleLock { get; set; }

    public int SnapPitch(int pitch)
    {
        if (!ScaleLock || ScaleMask is not { Length: 12 } mask) return pitch;
        if (mask[((pitch % 12) + 12) % 12]) return pitch;
        for (int d = 1; d <= 6; d++)
        {
            if (pitch - d >= MinPitch && mask[(((pitch - d) % 12) + 12) % 12]) return pitch - d;
            if (pitch + d <= MaxPitch && mask[(((pitch + d) % 12) + 12) % 12]) return pitch + d;
        }
        return pitch;
    }

    /// <summary>Play start ("play from here"), set by a click on the ruler.</summary>
    public int Marker { get; set; }
    /// <summary>Loop range [LoopFrom, LoopTo) set by dragging on the ruler; LoopTo &lt;= LoopFrom = none.</summary>
    public int LoopFrom { get; set; }
    public int LoopTo { get; set; }
    public bool HasLoop => LoopTo > LoopFrom;

    /// <summary>Step of the record cursor (drawn while <see cref="CursorMode"/> is on).</summary>
    public int CursorStep { get; set; }
    /// <summary>Step-record mode: the cursor is shown, and a click on empty space moves it instead of adding a note.</summary>
    public bool CursorMode { get; set; }

    /// <summary>Row / step under the mouse (-1 = none).</summary>
    public int HoverPitch { get; private set; } = -1;
    public int HoverStep { get; private set; } = -1;
    /// <summary>What is under the mouse: "note", "edge", "empty", "ruler", "keys" or "".</summary>
    public string HoverZone { get; private set; } = "";

    // ------------------------------------------------------------------ events

    /// <summary>Raised after every finished edit, with a short label for the undo history ("move 3 notes").</summary>
    public event Action<string>? Edited;
    /// <summary>A note the user should hear (clicked, added, moved to another pitch).</summary>
    public event Action<Note>? Audition;
    /// <summary>A key of the keyboard column was clicked.</summary>
    public event Action<int>? KeyPressed;
    public event Action? SelectionChanged;
    public event Action? HoverChanged;
    /// <summary>The marker or the loop range changed.</summary>
    public event Action? TransportChanged;
    /// <summary>Right click: position (element coordinates) and the note under it, if any.</summary>
    public event Action<Point, Note?>? ContextRequested;

    // ------------------------------------------------------------------ selection

    readonly HashSet<Note> _selection = new(ReferenceEqualityComparer.Instance);
    public IReadOnlyCollection<Note> Selection => _selection;

    /// <summary>The selected notes that still live on the current channel, in time order.</summary>
    public List<Note> SelectedNotes()
    {
        var ch = Current;
        if (ch == null || _selection.Count == 0) return new List<Note>();
        return ch.Notes.Where(_selection.Contains).ToList();
    }

    public void Select(IEnumerable<Note> notes, bool add = false)
    {
        if (!add) _selection.Clear();
        foreach (var n in notes) _selection.Add(n);
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    public void ClearSelection()
    {
        if (_selection.Count == 0) return;
        _selection.Clear();
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    public void SelectAll()
    {
        if (Current is { } ch) Select(ch.Notes);
    }

    /// <summary>Drop selected notes that no longer exist (after an edit from outside).</summary>
    void PruneSelection()
    {
        if (_selection.Count == 0) return;
        var ch = Current;
        int before = _selection.Count;
        if (ch == null) _selection.Clear();
        else
        {
            var alive = new HashSet<Note>(ch.Notes, ReferenceEqualityComparer.Instance);
            _selection.RemoveWhere(n => !alive.Contains(n));
        }
        if (_selection.Count != before) SelectionChanged?.Invoke();
    }

    // ------------------------------------------------------------------ commands (also used by keyboard shortcuts, menus and tests)

    /// <summary>Add a note to the selected channel the way a mouse click does (overlaps resolved, Edited raised).</summary>
    public void InsertNote(Note n, string label = "add note")
    {
        var ch = Current;
        if (ch == null) return;
        ch.Place(n, Polyphony);
        NotesEdited(label);
    }

    // Even resizing can remove the last accidental through overlap resolution.
    void NotesEdited(string label)
    {
        UpdateRows();
        Edited?.Invoke(label);
    }

    static string Count(int n) => n == 1 ? "1 note" : n + " notes";

    /// <summary>Single-pitch nudges follow visible rows; larger transpositions remain in semitones.</summary>
    public bool MoveSelection(int dStep, int dPitch)
    {
        var ch = Current;
        var sel = SelectedNotes();
        if (ch == null || Song == null || sel.Count == 0) return false;
        var (ds, dp) = MoveNotes(sel, dStep, dPitch, RangeMin, RangeMax, byRow: dPitch is 1 or -1);
        if (ds == 0 && dp == 0) return false;
        Select(NoteEdit.Settle(ch, sel, Polyphony));
        if (dp != 0 && sel.Count > 0) Audition?.Invoke(sel[0]);
        NotesEdited("move " + Count(sel.Count));
        return true;
    }

    (int steps, int pitchDelta) MoveNotes(List<Note> notes, int steps, int delta, int min, int max, bool byRow)
    {
        bool folded = byRow && _pitches.Length != Chromatic.Length;
        var (ds, dp) = NoteEdit.ClampMove(notes, steps, folded ? 0 : delta, Song!.LengthSteps, min, max);
        if (folded)
        {
            // Constrain the whole block in visible rows, not in half steps.
            int bottom = Array.FindIndex(_pitches, p => p >= min);
            int top = Array.FindLastIndex(_pitches, p => p <= max);
            int low = Array.BinarySearch(_pitches, notes.Min(n => n.Pitch));
            int high = Array.BinarySearch(_pitches, notes.Max(n => n.Pitch));
            dp = bottom < 0 || top < bottom ? 0 : Math.Clamp(delta, Math.Min(0, bottom - low), Math.Max(0, top - high));
        }
        foreach (var n in notes)
        {
            n.Step += ds;
            n.Pitch = folded ? _pitches[Array.BinarySearch(_pitches, n.Pitch) + dp] : n.Pitch + dp;
        }
        return (ds, dp);
    }

    public bool ResizeSelection(int delta)
    {
        var ch = Current;
        var sel = SelectedNotes();
        if (ch == null || sel.Count == 0 || !NoteEdit.Resize(sel, delta)) return false;
        Select(NoteEdit.Settle(ch, sel, Polyphony));
        NotesEdited("resize " + Count(sel.Count));
        return true;
    }

    public bool DeleteSelection(string verb = "delete")
    {
        var ch = Current;
        var sel = SelectedNotes();
        if (ch == null || sel.Count == 0) return false;
        ch.Notes.RemoveAll(_selection.Contains);
        ClearSelection();
        NotesEdited(verb + " " + Count(sel.Count));
        return true;
    }

    public bool SetSelectionVolume(int volume)
    {
        var sel = SelectedNotes();
        if (sel.Count == 0) return false;
        volume = Math.Clamp(volume, 1, 15);
        bool changed = false;
        foreach (var n in sel) if (n.Volume != volume) { n.Volume = volume; changed = true; }
        if (!changed) return false;
        Edited?.Invoke("set volume of " + Count(sel.Count));
        InvalidateVisual();
        return true;
    }

    public bool SetSelectionInstrument(int? instrumentId)
    {
        var sel = SelectedNotes();
        if (sel.Count == 0) return false;
        foreach (var n in sel) n.Instrument = instrumentId;
        Edited?.Invoke("set instrument of " + Count(sel.Count));
        InvalidateVisual();
        return true;
    }

    /// <summary>Paste copies of the notes at a step on the selected channel; the pasted notes become the selection.</summary>
    public EditReport? Paste(IReadOnlyList<Note> clip, int atStep, int maxSteps, string verb = "paste")
    {
        var ch = Current;
        if (ch == null || Song == null || clip.Count == 0) return null;
        var placed = NoteEdit.Paste(ch, clip, atStep, RangeMin, RangeMax, Polyphony, maxSteps, out var report);
        if (placed.Count == 0) return report;
        int end = placed.Max(n => n.End);
        Song.LengthSteps = NoteEdit.LengthFor(end, Song.StepsPerBeat, Song.LengthSteps, maxSteps);
        Select(placed);
        Refresh();
        Edited?.Invoke(verb + " " + Count(placed.Count));
        return report;
    }

    int RangeMin => Math.Max(MinPitch, Spec?.MinNote ?? MinPitch);
    int RangeMax => Math.Min(MaxPitch, Math.Max(RangeMin, Spec?.MaxNote ?? MaxPitch));

    // ------------------------------------------------------------------ geometry

    public void SetZoom(double stepW, double rowH)
    {
        StepW = Math.Clamp(stepW, MinStepW, MaxStepW);
        RowH = Math.Clamp(Math.Round(rowH), MinRowH, MaxRowH);
        Refresh();
    }

    public void Refresh()
    {
        PruneSelection();
        // a little air after the last bar so the end of the song is visible and notes can be dragged out to it
        Width = Gutter + (Song?.LengthSteps ?? 64) * StepW + 40;
        UpdateRows();
    }

    // Ascending so a positive keyboard nudge goes up; screen Y runs the other way.
    static readonly int[] Chromatic = Enumerable.Range(MinPitch, MaxPitch - MinPitch + 1).ToArray();
    int[] _pitches = Chromatic;

    void UpdateRows()
    {
        // Fall back to chromatic rows for the entire channel, not just the viewport.
        _pitches = FoldScale && ScaleMask is { Length: 12 } mask && mask.Contains(true)
            && Current?.Notes.Any(n => n.Pitch is < MinPitch or > MaxPitch || !mask[n.Pitch % 12]) != true
            ? Chromatic.Where(p => mask[p % 12]).ToArray() : Chromatic;
        Height = RulerH + _pitches.Length * RowH;
        InvalidateVisual();
    }

    public double XOf(double step) => Gutter + step * StepW;
    public double YOf(int pitch) => PitchY(pitch);

    /// <summary>Top of a row in element coordinates. Hidden pitches use the nearest visible row.</summary>
    public double PitchY(int pitch)
    {
        int i = Array.BinarySearch(_pitches, pitch);
        if (i < 0)
        {
            i = ~i;
            if (i == _pitches.Length || (i > 0 && pitch - _pitches[i - 1] <= _pitches[i] - pitch)) i--;
        }
        return RulerH + (_pitches.Length - 1 - i) * RowH;
    }

    /// <summary>MIDI pitch of the row containing y, clamped to the visible keyboard.</summary>
    public double PitchAtY(double y) => PitchAt(y);
    int RowAt(double y) => _pitches.Length - 1 - (int)Math.Clamp(Math.Floor((y - RulerH) / RowH), 0, _pitches.Length - 1);
    int PitchAt(double y) => _pitches[RowAt(y)];
    int StepAt(double x) => (int)Math.Floor((x - Gutter) / StepW);
    static bool IsBlack(int pitch) => (pitch % 12) is 1 or 3 or 6 or 8 or 10;

    Rect Visible => View.Width > 0 && View.Height > 0 ? View : new Rect(0, 0, ActualWidth, ActualHeight);

    Note? Hit(Channel ch, int step, int pitch) => ch.Notes.LastOrDefault(n => n.Pitch == pitch && step >= n.Step && step < n.End);

    bool OnEdge(Note n, double x) => x > XOf(n.End) - Math.Min(6, Math.Max(2, n.Length * StepW / 3));

    // ------------------------------------------------------------------ rendering

    protected override void OnRender(DrawingContext dc)
    {
        bool daw = UiTheme.IsDaw;
        var bg = daw ? DawBg : Bg;
        var blackRow = daw ? DawBlackRow : BlackRow;
        var outOfRange = daw ? DawOutOfRange : OutOfRange;
        var beyondEnd = daw ? DawBeyondEnd : BeyondEnd;
        var scaleRow = daw ? DawScaleRow : ScaleRow;
        var scaleRoot = daw ? DawScaleRoot : ScaleRoot;
        var hoverRow = daw ? DawHoverRow : HoverRow;
        var gutterBg = daw ? DawGutterBg : GutterBg;
        var gutterBlack = daw ? DawGutterBlack : GutterBlack;
        var gutterHover = daw ? DawGutterHover : GutterHover;
        var labelBrush = daw ? DawLabelBrush : LabelBrush;
        var noteText = daw ? DawNoteText : NoteText;
        var outline = daw ? DawOutline : Outline;
        var highlight = daw ? DawHighlight : Highlight;
        var selFill = daw ? DawSelFill : SelFill;
        var selOutline = daw ? DawSelOutline : SelOutline;
        var rulerBg = daw ? DawRulerBg : RulerBg;
        var rulerText = daw ? DawRulerText : RulerText;
        var loopFill = daw ? DawLoopFill : LoopFill;
        var loopBar = daw ? DawLoopBar : LoopBar;
        var markerBrush = daw ? DawMarkerBrush : MarkerBrush;
        var markerPen = daw ? DawMarkerPen : MarkerPen;
        var stepPen = daw ? DawStepPen : StepPen;
        var beatPen = daw ? DawBeatPen : BeatPen;
        var barPen = daw ? DawBarPen : BarPen;
        var rowPen = daw ? DawRowPen : RowPen;
        var keyPen = daw ? DawKeyPen : KeyPen;
        var rulerTick = daw ? DawRulerTick : RulerTick;

        var v = Visible;
        dc.DrawRectangle(bg, null, v);
        if (Song == null || v.Width <= Gutter || v.Height <= RulerH) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        int len = Song.LengthSteps, spb = Math.Max(1, Song.StepsPerBeat), bar = spb * 4;
        double gridLeft = v.X + Gutter, gridTop = v.Y + RulerH;
        int s0 = Math.Max(0, (int)Math.Floor((gridLeft - Gutter) / StepW)), s1 = Math.Min(len, (int)Math.Ceiling((v.Right - Gutter) / StepW));
        int top = RowAt(gridTop), bottom = RowAt(v.Bottom);
        bool folded = _pitches.Length < Chromatic.Length;
        double endX = XOf(len);
        var spec = Spec;

        // rows
        for (int i = bottom; i <= top; i++)
        {
            int p = _pitches[i];
            double y = YOf(p);
            var row = new Rect(gridLeft, y, v.Right - gridLeft, RowH);
            if (IsBlack(p)) dc.DrawRectangle(blackRow, null, row);
            if (ScaleMask is { Length: 12 } mask && mask[p % 12]) dc.DrawRectangle(p % 12 == ScaleRootPitchClass ? scaleRoot : scaleRow, null, row);
            if (spec != null && (p < spec.MinNote || p > spec.MaxNote)) dc.DrawRectangle(outOfRange, null, row);
            if (p == HoverPitch && _mode == Drag.None) dc.DrawRectangle(hoverRow, null, row);
            if (p % 12 == 0) dc.DrawLine(rowPen, new Point(gridLeft, y + RowH + 0.5), new Point(v.Right, y + RowH + 0.5));
        }

        // grid: steps only when they are wide enough to read, beats when they are
        for (int s = s0; s <= s1; s++)
        {
            Pen? pen = s % bar == 0 ? barPen : s % spb == 0 ? (StepW * spb >= 8 ? beatPen : null) : StepW >= 7 ? stepPen : null;
            if (pen == null) continue;
            double x = Math.Round(XOf(s)) + 0.5;
            dc.DrawLine(pen, new Point(x, gridTop), new Point(x, v.Bottom));
        }
        if (endX < v.Right) dc.DrawRectangle(beyondEnd, null, new Rect(Math.Max(gridLeft, endX), gridTop, v.Right - Math.Max(gridLeft, endX), v.Bottom - gridTop));
        if (HasLoop) dc.DrawRectangle(loopFill, null, new Rect(XOf(LoopFrom), gridTop, (LoopTo - LoopFrom) * StepW, v.Bottom - gridTop));

        // notes: other channels first (faint), then the selected one on top
        bool labels = RowH >= 11 && StepW >= 9;
        Dictionary<int, string>? drumNames = null;
        for (int pass = 0; pass < 2; pass++)
            for (int c = 0; c < Song.Channels.Count; c++)
            {
                bool selected = c == SelectedChannel;
                if (selected != (pass == 1)) continue;
                if (!selected && (!ShowGhosts || Song.Channels[c].Muted)) continue;
                var brush = selected ? NoteBrushes[c % NoteBrushes.Length] : GhostBrushes[c % GhostBrushes.Length];
                foreach (var n in Song.Channels[c].Notes)
                {
                    if (n.End < s0 || n.Step > s1 || n.Pitch < _pitches[bottom] || n.Pitch > _pitches[top]) continue;
                    if (!selected && folded && Array.BinarySearch(_pitches, n.Pitch) < 0) continue;
                    var r = new Rect(XOf(n.Step) + 1, YOf(n.Pitch) + 1, Math.Max(2, n.Length * StepW - 2), RowH - 2);
                    if (!selected)
                    {
                        if (daw) dc.DrawRoundedRectangle(brush, null, r, 2, 2);
                        else dc.DrawRectangle(brush, null, r);
                        continue;
                    }
                    bool sel = _selection.Contains(n);
                    if (daw)
                    {
                        dc.DrawRoundedRectangle(sel ? selOutline : outline, null, new Rect(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), 2.5, 2.5);
                        dc.PushOpacity(sel ? 1 : 0.58 + 0.42 * Math.Clamp(n.Volume, 0, 15) / 15.0);
                        dc.DrawRoundedRectangle(sel ? selFill : brush, null, r, 2, 2);
                        dc.Pop();
                        if (r.Width >= 4 && RowH >= 9)
                            dc.DrawRectangle(highlight, null, new Rect(r.X + 1, r.Y, Math.Max(1, r.Width - 2), 1.5));
                    }
                    else
                    {
                        // pixel-art block: dark outline, flat fill, light top-left and dark bottom bevel
                        dc.DrawRectangle(sel ? selOutline : outline, null, new Rect(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2));
                        dc.PushOpacity(sel ? 1 : 0.55 + 0.45 * Math.Clamp(n.Volume, 0, 15) / 15.0);
                        dc.DrawRectangle(sel ? selFill : brush, null, r);
                        dc.Pop();
                        if (r.Width >= 4 && RowH >= 9)
                        {
                            dc.DrawRectangle(highlight, null, new Rect(r.X, r.Y, r.Width, 2));
                            dc.DrawRectangle(highlight, null, new Rect(r.X, r.Y, 2, r.Height));
                            dc.DrawRectangle(Lowlight, null, new Rect(r.X, r.Bottom - 2, r.Width, 2));
                        }
                    }
                    // Use the existing six-pixel right-edge hit area, leaving the body free for moving.
                    bool handle = sel && r.Width >= 10;
                    if (handle)
                    {
                        double h = Math.Max(2, r.Height - 4);
                        dc.DrawRectangle(noteText, null, new Rect(r.Right - 3, r.Y + (r.Height - h) / 2, 2, h));
                    }
                    double textWidth = r.Width - (handle ? 10 : 5);
                    if (labels && textWidth >= 15)
                    {
                        string text = Music.NoteName(n.Pitch);
                        if (n.Instrument is int id)
                        {
                            drumNames ??= Song.Instruments.Where(i => i.DefaultNote != null).GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First().Name);
                            if (drumNames.TryGetValue(id, out var dn)) text = dn;
                        }
                        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, Math.Min(10, RowH - 3), noteText, dpi)
                            { MaxTextWidth = textWidth, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                        dc.DrawText(ft, new Point(r.X + 3, r.Y + (r.Height - ft.Height) / 2));
                    }
                }
            }

        if (CursorMode)
        {
            double cx = XOf(CursorStep);
            dc.DrawRectangle(CursorFill, null, new Rect(cx, gridTop, Math.Max(1, DefaultLength) * StepW, v.Bottom - gridTop));
            dc.DrawLine(CursorPen, new Point(cx + 1, gridTop), new Point(cx + 1, v.Bottom));
        }
        {
            double mx = Math.Round(XOf(Marker)) + 0.5;
            if (mx >= gridLeft) dc.DrawLine(markerPen, new Point(mx, gridTop), new Point(mx, v.Bottom));
        }
        if (_mode == Drag.Band)
            dc.DrawRectangle(BandFill, BandPen, new Rect(new Point(Math.Max(gridLeft, _bandFrom.X), Math.Max(gridTop, _bandFrom.Y)), new Point(Math.Max(gridLeft, _bandTo.X), Math.Max(gridTop, _bandTo.Y))));

        // ruler (stays at the top)
        dc.DrawRectangle(rulerBg, null, new Rect(v.X, v.Y, v.Width, RulerH));
        if (HasLoop) dc.DrawRectangle(loopBar, null, new Rect(XOf(LoopFrom), v.Y + RulerH - 5, (LoopTo - LoopFrom) * StepW, 4));
        int every = 1;
        while (every * bar * StepW < 34) every *= 2;
        for (int s = s0 - s0 % bar; s <= s1; s += bar)
        {
            if (s < 0) continue;
            double x = Math.Round(XOf(s)) + 0.5;
            dc.DrawLine(rulerTick, new Point(x, v.Y + (s / bar % every == 0 ? 2 : RulerH - 6)), new Point(x, v.Y + RulerH));
            if (s / bar % every != 0 || s >= len) continue;
            var ft = new FormattedText((s / bar + 1).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, rulerText, dpi);
            dc.DrawText(ft, new Point(x + 3, v.Y + 2));
        }
        if (StepW * spb >= 12)
            for (int s = s0 - s0 % spb; s <= s1; s += spb)
                if (s >= 0 && s % bar != 0)
                {
                    double x = Math.Round(XOf(s)) + 0.5;
                    dc.DrawLine(rulerTick, new Point(x, v.Y + RulerH - 4), new Point(x, v.Y + RulerH));
                }
        {
            double mx = XOf(Marker);
            var tri = new StreamGeometry();
            using (var g = tri.Open())
            {
                g.BeginFigure(new Point(mx - 5, v.Y + RulerH - 9), true, true);
                g.LineTo(new Point(mx + 6, v.Y + RulerH - 9), true, false);
                g.LineTo(new Point(mx + 0.5, v.Y + RulerH), true, false);
            }
            tri.Freeze();
            dc.DrawGeometry(markerBrush, null, tri);
        }
        dc.DrawRectangle(outline, null, new Rect(v.X, v.Y + RulerH - 1, v.Width, 1));

        // keyboard column (stays at the left)
        double gx = v.X;
        dc.DrawRectangle(gutterBg, null, new Rect(gx, gridTop, Gutter, v.Bottom - gridTop));
        for (int i = bottom; i <= top; i++)
        {
            int p = _pitches[i];
            double y = YOf(p);
            bool hover = p == HoverPitch;
            if (IsBlack(p)) dc.DrawRectangle(gutterBlack, null, new Rect(gx, y, Gutter * 0.45, RowH));
            if (hover) dc.DrawRectangle(gutterHover, null, new Rect(gx, y, Gutter - 2, RowH));
            if (spec != null && (p < spec.MinNote || p > spec.MaxNote)) dc.DrawRectangle(GutterDim, null, new Rect(gx, y, Gutter - 2, RowH));
            if ((p % 12 == 0 || hover || folded || RowH >= 15) && RowH >= 9)
            {
                var ft = new FormattedText(Music.NoteName(p), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, Math.Min(10, RowH - 2), labelBrush, dpi);
                dc.DrawText(ft, new Point(gx + Gutter - ft.Width - 3, y + (RowH - ft.Height) / 2));
            }
            if (folded || p % 12 is 0 or 5) dc.DrawLine(keyPen, new Point(gx, y + RowH + 0.5), new Point(gx + Gutter, y + RowH + 0.5));
        }
        dc.DrawRectangle(outline, null, new Rect(gx + Gutter - 2, gridTop, 2, v.Bottom - gridTop));
        dc.DrawRectangle(rulerBg, null, new Rect(gx, v.Y, Gutter - 2, RulerH - 1));
        var corner = new FormattedText("BAR", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 10, rulerText, dpi);
        dc.DrawText(corner, new Point(gx + (Gutter - 2 - corner.Width) / 2, v.Y + 3));
    }

    // ------------------------------------------------------------------ mouse

    enum Drag { None, Move, Resize, Create, Band, Erase, Ruler }

    Drag _mode;
    Channel? _dragChannel;
    Note? _dragNote;
    readonly List<(Note note, int step, int pitch, int length)> _origin = new();
    readonly HashSet<Note> _bandBase = new(ReferenceEqualityComparer.Instance);
    List<Note>? _copies, _copySources;
    Point _bandFrom, _bandTo;
    int _downStep, _downRow, _lastPitch, _erased, _rulerDown;
    bool _changed, _collapseOnUp, _lengthDrag;

    /// <summary>True while a mouse drag is in progress.</summary>
    public bool IsDragging => _mode != Drag.None;

    /// <summary>Abandon a drag in progress; with <paramref name="revert"/> the notes go back to where they were.</summary>
    public void CancelDrag(bool revert = true)
    {
        if (_mode == Drag.None) return;
        var mode = _mode;
        _mode = Drag.None;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (revert && _dragChannel != null && ReferenceEquals(_dragChannel, Current))
        {
            if (mode is Drag.Move or Drag.Resize)
            {
                if (_copies != null)
                {
                    var set = new HashSet<Note>(_copies, ReferenceEqualityComparer.Instance);
                    _dragChannel.Notes.RemoveAll(set.Contains);
                    _selection.RemoveWhere(set.Contains);
                }
                else foreach (var (n, s, p, l) in _origin) { n.Step = s; n.Pitch = p; n.Length = l; }
            }
            else if (mode == Drag.Create && _dragNote != null) _dragChannel.Notes.Remove(_dragNote);
        }
        _origin.Clear();
        _copies = null;
        _dragNote = null;
        _dragChannel = null;
        InvalidateVisual();
    }

    void BeginNoteDrag(Channel ch, Note hit, bool resize, bool copy)
    {
        _dragChannel = ch;
        _dragNote = hit;
        _changed = false;
        _copies = null;
        var sel = SelectedNotes();
        if (copy && !resize)
        {
            // Ctrl+drag: leave the originals, drag copies
            var map = sel.ToDictionary(n => n, NoteEdit.Clone, (IEqualityComparer<Note>)ReferenceEqualityComparer.Instance);
            _copies = map.Values.ToList();
            _copySources = sel;
            ch.Notes.AddRange(_copies);
            _dragNote = map[hit];
            _selection.Clear();
            foreach (var n in _copies) _selection.Add(n);
            sel = _copies;
            SelectionChanged?.Invoke();
        }
        _origin.Clear();
        foreach (var n in sel) _origin.Add((n, n.Step, n.Pitch, n.Length));
        _lastPitch = _dragNote.Pitch;
        _mode = resize ? Drag.Resize : Drag.Move;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        if (Current == null) return;
        e.Handled = true;
        Press(e.GetPosition(this), Keyboard.Modifiers, e.ClickCount);
        if (IsDragging) CaptureMouse();
    }

    internal void Press(Point pos, ModifierKeys modifiers = ModifierKeys.None, int clicks = 1)
    {
        var ch = Current;
        var v = Visible;
        if (ch == null || Song == null) return;
        int step = StepAt(pos.X), pitch = PitchAt(pos.Y);
        _downStep = step; _downRow = RowAt(pos.Y);

        if (pos.Y < v.Y + RulerH)
        {
            if (pos.X < v.X + Gutter) return;
            _rulerDown = Math.Clamp(step, 0, Math.Max(0, Song.LengthSteps - 1));
            _mode = Drag.Ruler;
            _changed = false;
            return;
        }
        if (pos.X < v.X + Gutter) { KeyPressed?.Invoke(pitch); return; }
        if (step < 0) return;

        bool shift = (modifiers & ModifierKeys.Shift) != 0, ctrl = (modifiers & ModifierKeys.Control) != 0;
        var hit = step < Song.LengthSteps ? Hit(ch, step, pitch) : null;

        if (Tool == RollTool.Erase)
        {
            _mode = Drag.Erase; _dragChannel = ch; _erased = 0;
            if (hit != null) { ch.Notes.Remove(hit); _selection.Remove(hit); _erased++; InvalidateVisual(); }
            return;
        }
        if (hit != null)
        {
            if (Tool == RollTool.Select && clicks == 2)
            {
                ch.Notes.Remove(hit);
                _selection.Remove(hit);
                SelectionChanged?.Invoke();
                NotesEdited("delete note");
                InvalidateVisual();
                return;
            }
            _collapseOnUp = false;
            if (shift)
            {
                // Shift+click toggles the note in the selection (no drag)
                if (!_selection.Remove(hit)) _selection.Add(hit);
                SelectionChanged?.Invoke();
                InvalidateVisual();
                return;
            }
            if (!_selection.Contains(hit)) { _selection.Clear(); _selection.Add(hit); SelectionChanged?.Invoke(); }
            else _collapseOnUp = _selection.Count > 1;
            BeginNoteDrag(ch, hit, OnEdge(hit, pos.X), ctrl);
            Audition?.Invoke(hit);
            InvalidateVisual();
            return;
        }
        if (step >= Song.LengthSteps) { ClearSelection(); return; }

        if (Tool == RollTool.Select || shift)
        {
            _bandBase.Clear();
            if (shift) foreach (var n in _selection) _bandBase.Add(n);
            else if (_selection.Count > 0) { _selection.Clear(); SelectionChanged?.Invoke(); }
            _bandFrom = _bandTo = pos;
            _mode = Drag.Band; _dragChannel = ch;
            InvalidateVisual();
            return;
        }
        if (CursorMode)
        {
            CursorStep = step;
            ClearSelection();
            InvalidateVisual();
            return;
        }
        // DRAW: add a note; dragging to the right sets its length
        int drawPitch = SnapPitch(pitch);
        var note = new Note { Step = step, Pitch = drawPitch, Length = Math.Max(1, DefaultLength), Volume = 15 };
        ch.Place(note, Polyphony);
        _selection.Clear();
        _selection.Add(note);
        SelectionChanged?.Invoke();
        _dragChannel = ch; _dragNote = note; _mode = Drag.Create; _changed = true; _lengthDrag = false;
        Audition?.Invoke(note);
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        if (IsDragging && !IsMouseCaptured) return;
        DragTo(pos);
    }

    internal void DragTo(Point pos)
    {
        int step = StepAt(pos.X), pitch = PitchAt(pos.Y);
        if (_mode == Drag.None) { UpdateHover(pos, step, pitch); return; }
        if (Song == null) return;
        if (_mode != Drag.Ruler && !ReferenceEquals(_dragChannel, Current)) return;

        switch (_mode)
        {
            case Drag.Ruler:
            {
                int s = Math.Clamp(step, 0, Song.LengthSteps - 1);
                if (s == _rulerDown && !_changed) break;
                _changed = true;
                LoopFrom = Math.Min(s, _rulerDown);
                LoopTo = Math.Max(s, _rulerDown) + 1;
                TransportChanged?.Invoke();
                InvalidateVisual();
                break;
            }
            case Drag.Create:
            {
                // the note keeps NOTE LEN until the mouse leaves the step it was put on; from then on the drag sets the length
                if (step != _downStep) _lengthDrag = true;
                int lenNow = _lengthDrag ? Math.Max(1, step - _dragNote!.Step + 1) : Math.Max(1, DefaultLength);
                lenNow = Math.Min(lenNow, Math.Max(1, Song.LengthSteps - _dragNote!.Step));
                if (lenNow != _dragNote!.Length) { _dragNote.Length = lenNow; InvalidateVisual(); }
                break;
            }
            case Drag.Resize:
            {
                int delta = step - _downStep;
                bool any = false;
                foreach (var (n, _, _, l) in _origin)
                {
                    int len = Math.Min(Math.Max(1, l + delta), Math.Max(1, Song.LengthSteps - n.Step));
                    if (len != n.Length) { n.Length = len; any = true; }
                }
                if (any) { _changed = true; InvalidateVisual(); }
                break;
            }
            case Drag.Move:
            {
                // measure the move from where the notes started, so a block that hits an edge keeps its shape
                foreach (var (n, s, p, _) in _origin) { n.Step = s; n.Pitch = p; }
                var notes = _origin.Select(o => o.note).ToList();
                var (ds, dp) = MoveNotes(notes, step - _downStep, RowAt(pos.Y) - _downRow, RangeMinForDrag, RangeMaxForDrag, byRow: true);
                if (ds != 0 || dp != 0 || _changed)
                {
                    if (ds != 0 || dp != 0) _changed = true;
                    if (_dragNote != null && _dragNote.Pitch != _lastPitch) { _lastPitch = _dragNote.Pitch; Audition?.Invoke(_dragNote); }
                    InvalidateVisual();
                }
                break;
            }
            case Drag.Band:
            {
                _bandTo = pos;
                var ch = _dragChannel!;
                _selection.Clear();
                foreach (var n in _bandBase) _selection.Add(n);
                foreach (var n in NoteEdit.InRect(ch, StepAt(_bandFrom.X), step, PitchAt(_bandFrom.Y), pitch)) _selection.Add(n);
                SelectionChanged?.Invoke();
                InvalidateVisual();
                break;
            }
            case Drag.Erase:
            {
                var hit = step >= 0 ? Hit(_dragChannel!, step, pitch) : null;
                if (hit != null) { _dragChannel!.Notes.Remove(hit); _selection.Remove(hit); _erased++; InvalidateVisual(); }
                break;
            }
        }
    }

    // while dragging, notes may be carried across the whole keyboard of the roll; out-of-range rows are shaded as a warning
    int RangeMinForDrag => MinPitch;
    int RangeMaxForDrag => MaxPitch;

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_mode == Drag.None) return;
        e.Handled = true;
        FinishDrag();
    }

    internal void FinishDrag()
    {
        if (_mode == Drag.None) return;
        var mode = _mode;
        var ch = _dragChannel;
        _mode = Drag.None;
        if (IsMouseCaptured) ReleaseMouseCapture();

        if (mode == Drag.Ruler)
        {
            if (!_changed)
            {
                // a plain click: play from here, and forget the loop range
                Marker = _rulerDown;
                LoopFrom = LoopTo = 0;
                TransportChanged?.Invoke();
            }
            InvalidateVisual();
            return;
        }
        // Tools and scripts can change the song between mouse-down and mouse-up (they run between mouse messages):
        // finish the drag only on the channel it started on.
        bool same = ch != null && ReferenceEquals(ch, Current);
        switch (mode)
        {
            case Drag.Create:
                if (same && _dragNote != null && ch!.Notes.Contains(_dragNote))
                {
                    Select(NoteEdit.Settle(ch, new[] { _dragNote }, Polyphony));
                    NotesEdited("add note");
                }
                break;
            case Drag.Move:
            case Drag.Resize:
                if (same && _changed)
                {
                    var moved = _origin.Select(o => o.note).Where(ch!.Notes.Contains).ToList();
                    Select(NoteEdit.Settle(ch, moved, Polyphony));
                    NotesEdited((_copies != null ? "copy " : mode == Drag.Resize ? "resize " : "move ") + Count(moved.Count));
                }
                else if (same && _copies != null)
                {
                    // Ctrl+click without a drag: no copy
                    var set = new HashSet<Note>(_copies, ReferenceEqualityComparer.Instance);
                    ch!.Notes.RemoveAll(set.Contains);
                    _selection.Clear();
                    foreach (var n in _copySources ?? new List<Note>()) _selection.Add(n);
                    SelectionChanged?.Invoke();
                }
                else if (same && _collapseOnUp && _dragNote != null)
                {
                    // a click on one note of a multi-selection selects just that note
                    _selection.Clear();
                    _selection.Add(_dragNote);
                    SelectionChanged?.Invoke();
                }
                break;
            case Drag.Erase:
                if (same && _erased > 0)
                {
                    SelectionChanged?.Invoke();
                    NotesEdited("erase " + Count(_erased));
                }
                break;
        }
        _origin.Clear();
        _copies = null;
        _dragNote = null;
        _dragChannel = null;
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        // capture taken away (Alt+Tab, a dialog): put everything back
        if (_mode != Drag.None) CancelDrag(true);
        base.OnLostMouseCapture(e);
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        if (_mode != Drag.None) { CancelDrag(true); e.Handled = true; return; }
        var ch = Current;
        var pos = e.GetPosition(this);
        var v = Visible;
        if (ch == null || Song == null) return;
        e.Handled = true;
        if (pos.Y < v.Y + RulerH)
        {
            if (HasLoop) { LoopFrom = LoopTo = 0; TransportChanged?.Invoke(); InvalidateVisual(); }
            return;
        }
        if (pos.X < v.X + Gutter) return;
        int step = StepAt(pos.X);
        var hit = step >= 0 ? Hit(ch, step, PitchAt(pos.Y)) : null;
        if (hit != null && !_selection.Contains(hit)) Select(new[] { hit });
        _downStep = Math.Max(0, step);
        ContextRequested?.Invoke(pos, hit);
    }

    /// <summary>Step of the last mouse press (where "paste here" goes).</summary>
    public int LastClickStep => Math.Max(0, _downStep);

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (HoverPitch != -1 || HoverStep != -1)
        {
            HoverPitch = HoverStep = -1;
            HoverZone = "";
            HoverChanged?.Invoke();
            InvalidateVisual();
        }
        base.OnMouseLeave(e);
    }

    void UpdateHover(Point pos, int step, int pitch)
    {
        var v = Visible;
        var ch = Current;
        string zone;
        Cursor cursor = Cursors.Arrow;
        if (pos.Y < v.Y + RulerH) { zone = pos.X < v.X + Gutter ? "" : "ruler"; pitch = -1; cursor = Cursors.Hand; }
        else if (pos.X < v.X + Gutter) { zone = "keys"; step = -1; cursor = Cursors.Hand; }
        else
        {
            var hit = ch != null && step >= 0 && Song != null && step < Song.LengthSteps ? Hit(ch, step, pitch) : null;
            if (hit == null) { zone = "empty"; cursor = Tool == RollTool.Draw && !CursorMode ? Cursors.Pen : Tool == RollTool.Select ? Cursors.Cross : Cursors.Arrow; }
            else if (Tool == RollTool.Erase) { zone = "note"; cursor = Cursors.No; }
            else if (OnEdge(hit, pos.X)) { zone = "edge"; cursor = Cursors.SizeWE; }
            else { zone = "note"; cursor = Cursors.SizeAll; }
        }
        if (Tool == RollTool.Erase && zone == "empty") cursor = Cursors.No;
        Cursor = cursor;
        bool rowChanged = pitch != HoverPitch;
        if (!rowChanged && step == HoverStep && zone == HoverZone) return;
        HoverPitch = pitch; HoverStep = step; HoverZone = zone;
        HoverChanged?.Invoke();
        if (rowChanged) InvalidateVisual();
    }
}

/// <summary>
/// Note volume lane under the piano roll: one bar per note of the selected channel on the roll's time axis. Drag to set
/// the volume (1..15); dragging on a selected note changes the whole selection together.
/// </summary>
public sealed class VelocityLane : FrameworkElement
{
    static readonly Brush Bg = Frozen(Color.FromRgb(0x06, 0x06, 0x20));
    static readonly Brush GutterBg = Frozen(Color.FromRgb(0x14, 0x1E, 0x78));
    static readonly Brush Edge = Frozen(Color.FromRgb(0x98, 0xA8, 0xF8));
    static readonly Brush Sel = Frozen(Color.FromRgb(0xFF, 0xF4, 0xB0));
    static readonly Pen BarPen = FrozenPen(Color.FromRgb(0x28, 0x30, 0x78), 1);
    static readonly Pen MidPen = FrozenPen(Color.FromRgb(0x16, 0x18, 0x48), 1);
    static readonly Brush DawBg = Frozen(Color.FromRgb(0x12, 0x15, 0x1A));
    static readonly Brush DawGutterBg = Frozen(Color.FromRgb(0x1F, 0x23, 0x2C));
    static readonly Brush DawEdge = Frozen(Color.FromRgb(0x42, 0x4B, 0x5B));
    static readonly Brush DawSel = Frozen(Color.FromRgb(0xE5, 0x9A, 0x2B));
    static readonly Pen DawBarPen = FrozenPen(Color.FromRgb(0x36, 0x3D, 0x4C), 1);
    static readonly Pen DawMidPen = FrozenPen(Color.FromRgb(0x22, 0x26, 0x30), 1);
    static readonly Typeface Face = new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static Pen FrozenPen(Color c, double t) { var p = new Pen(Frozen(c), t); p.Freeze(); return p; }

    public PianoRoll? Roll { get; set; }
    /// <summary>Horizontal scroll offset of the piano roll, so both share one time axis.</summary>
    public double Offset { get; set; }
    /// <summary>Raised when a drag ends and volumes changed: label for the undo history.</summary>
    public event Action<string>? Edited;

    const double Top = 4, Bottom = 3;
    bool _dragging, _changed;
    int _count;

    public VelocityLane() { ClipToBounds = true; Cursor = Cursors.SizeNS; }

    Channel? Current => Roll?.Song is { } s && Roll.SelectedChannel >= 0 && Roll.SelectedChannel < s.Channels.Count ? s.Channels[Roll.SelectedChannel] : null;

    protected override void OnRender(DrawingContext dc)
    {
        bool daw = UiTheme.IsDaw;
        var bg = daw ? DawBg : Bg;
        var gutterBg = daw ? DawGutterBg : GutterBg;
        var edge = daw ? DawEdge : Edge;
        var selBrush = daw ? DawSel : Sel;
        var barPen = daw ? DawBarPen : BarPen;
        var midPen = daw ? DawMidPen : MidPen;

        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));
        var roll = Roll;
        var ch = Current;
        if (roll?.Song == null || ch == null || w <= 0 || h <= 0) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, stepW = roll.StepW, x0 = PianoRoll.Gutter - Offset, span = h - Top - Bottom;
        int first = Math.Max(0, (int)Math.Floor(-x0 / stepW)), last = Math.Min(roll.Song.LengthSteps, (int)Math.Ceiling((w - x0) / stepW));
        int bar = Math.Max(1, roll.Song.StepsPerBeat) * 4;
        for (int s = first - first % bar; s <= last; s += bar)
        {
            double x = Math.Round(x0 + s * stepW) + 0.5;
            dc.DrawLine(barPen, new Point(x, 0), new Point(x, h));
        }
        dc.DrawLine(midPen, new Point(PianoRoll.Gutter, Top + span / 2 + 0.5), new Point(w, Top + span / 2 + 0.5));

        var color = PianoRoll.ChannelColors[roll.SelectedChannel % PianoRoll.ChannelColors.Length];
        var brush = Frozen(color);
        var selection = roll.Selection;
        double barW = Math.Clamp(stepW - 2, 2, 7);
        // unselected first, the selection on top
        for (int pass = 0; pass < 2; pass++)
            foreach (var n in ch.Notes)
            {
                if (n.Step < first - 1 || n.Step > last) continue;
                bool sel = selection.Contains(n);
                if (sel != (pass == 1)) continue;
                double bh = Math.Max(2, span * Math.Clamp(n.Volume, 0, 15) / 15.0), x = x0 + n.Step * stepW + 1;
                dc.DrawRectangle(sel ? selBrush : brush, null, new Rect(x, Top + span - bh, barW, bh));
                dc.DrawRectangle(sel ? selBrush : brush, null, new Rect(x, Top + span - bh, Math.Max(barW, Math.Min(n.Length * stepW - 2, 12)), 2));
            }

        dc.DrawRectangle(gutterBg, null, new Rect(0, 0, PianoRoll.Gutter - 2, h));
        var ft = new FormattedText("VOL", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, edge, dpi);
        dc.DrawText(ft, new Point((PianoRoll.Gutter - 2 - ft.Width) / 2, (h - ft.Height) / 2));
        dc.DrawRectangle(edge, null, new Rect(0, 0, w, 1));
    }

    void Apply(Point pos)
    {
        var roll = Roll;
        var ch = Current;
        if (roll == null || ch == null || pos.X < PianoRoll.Gutter) return;
        double span = ActualHeight - Top - Bottom;
        int volume = Math.Clamp((int)Math.Round((Top + span - pos.Y) / span * 15), 1, 15);
        int step = (int)Math.Floor((pos.X - PianoRoll.Gutter + Offset) / roll.StepW);
        // the notes that start on this step, else the note sounding here
        var hit = ch.Notes.Where(n => n.Step == step).ToList();
        if (hit.Count == 0) hit = ch.Notes.Where(n => step > n.Step && step < n.End).ToList();
        if (hit.Count == 0) return;
        IEnumerable<Note> targets = hit.Any(roll.Selection.Contains) ? roll.SelectedNotes() : hit;
        foreach (var n in targets)
            if (n.Volume != volume) { n.Volume = volume; _changed = true; _count++; }
        if (_changed) { InvalidateVisual(); roll.InvalidateVisual(); }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _dragging = true; _changed = false; _count = 0;
        CaptureMouse();
        Apply(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging && IsMouseCaptured) Apply(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        if (_changed) Edited?.Invoke("set note volume");
        e.Handled = true;
    }
}
