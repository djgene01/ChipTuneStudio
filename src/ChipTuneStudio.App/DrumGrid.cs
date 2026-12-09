using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App;

/// <summary>
/// Step sequencer for drums: one row per drum sound (DrumRow), one cell per step of the selected channel.
/// Left click toggles a hit and dragging paints (or erases, when the drag started on a hit); Shift+click cycles
/// ghost / normal / accent; Ctrl+click writes an accent; right click or right drag clears. Clicking a row name plays
/// the drum, the small box in front of it mutes the row for playback only. The hits are ordinary notes of the channel.
/// It shares the time axis (zoom), the play marker and the loop range with the piano roll.
/// </summary>
public sealed class DrumGrid : FrameworkElement
{
    public const double Gutter = 138, RowH = 22;
    const double RulerH = PianoRoll.RulerH, MuteW = 18;
    public const int Ghost = 6, Normal = 12, Accent = 15;

    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static Pen FrozenPen(Color c, double t) { var p = new Pen(Frozen(c), t); p.Freeze(); return p; }

    static readonly Brush Bg = Frozen(Color.FromRgb(0x0C, 0x0C, 0x30));
    static readonly Brush AltRow = Frozen(Color.FromRgb(0x08, 0x08, 0x26));
    static readonly Brush BeatCol = Frozen(Color.FromArgb(0x16, 0x98, 0xA8, 0xF8));
    static readonly Brush HoverRowBrush = Frozen(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF));
    static readonly Brush BeyondEnd = Frozen(Color.FromArgb(0xA0, 0x02, 0x02, 0x10));
    static readonly Brush NameBg = Frozen(Color.FromRgb(0x14, 0x1E, 0x78));
    static readonly Brush NameHover = Frozen(Color.FromRgb(0x24, 0x34, 0xA8));
    static readonly Brush NameText = Frozen(Color.FromRgb(0xF4, 0xF4, 0xFF));
    static readonly Brush ExtraText = Frozen(Color.FromRgb(0xB8, 0xC4, 0xF8));
    static readonly Brush MutedText = Frozen(Color.FromRgb(0x70, 0x78, 0xB0));
    static readonly Brush Outline = Frozen(Color.FromRgb(0x04, 0x04, 0x18));
    static readonly Brush Highlight = Frozen(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF));
    static readonly Brush Lowlight = Frozen(Color.FromArgb(0x70, 0x00, 0x00, 0x20));
    static readonly Brush AccentBrush = Frozen(Color.FromRgb(0xF8, 0xD8, 0x30));
    static readonly Brush TakenBrush = Frozen(Color.FromArgb(0x70, 0xFF, 0x8A, 0x70));
    static readonly Brush RulerBg = Frozen(Color.FromRgb(0x14, 0x1E, 0x78));
    static readonly Brush RulerText = Frozen(Color.FromRgb(0xD8, 0xE0, 0xFF));
    static readonly Brush LoopFill = Frozen(Color.FromArgb(0x22, 0x7C, 0xF0, 0x9C));
    static readonly Brush LoopBar = Frozen(Color.FromRgb(0x7C, 0xF0, 0x9C));
    static readonly Brush MarkerBrush = Frozen(Color.FromRgb(0x78, 0xE0, 0xF8));
    static readonly Brush MuteOn = Frozen(Color.FromRgb(0xFF, 0x8A, 0x70));
    static readonly Brush MuteOff = Frozen(Color.FromRgb(0x58, 0x68, 0xD0));
    static readonly Pen MarkerPen = FrozenPen(Color.FromRgb(0x78, 0xE0, 0xF8), 1);
    static readonly Pen StepPen = FrozenPen(Color.FromRgb(0x1C, 0x20, 0x58), 1);
    static readonly Pen BeatPen = FrozenPen(Color.FromRgb(0x30, 0x3A, 0x90), 1);
    static readonly Pen BarPen = FrozenPen(Color.FromRgb(0x68, 0x78, 0xE0), 1);
    static readonly Pen RowPen = FrozenPen(Color.FromRgb(0x1C, 0x20, 0x58), 1);
    static readonly Pen RulerTick = FrozenPen(Color.FromRgb(0x98, 0xA8, 0xF8), 1);

    static readonly Brush DawBg = Frozen(Color.FromRgb(0x18, 0x1B, 0x21));
    static readonly Brush DawAltRow = Frozen(Color.FromRgb(0x14, 0x17, 0x1C));
    static readonly Brush DawBeatCol = Frozen(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF));
    static readonly Brush DawHoverRow = Frozen(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
    static readonly Brush DawBeyondEnd = Frozen(Color.FromArgb(0x98, 0x0B, 0x0D, 0x10));
    static readonly Brush DawNameBg = Frozen(Color.FromRgb(0x1F, 0x23, 0x2C));
    static readonly Brush DawNameHover = Frozen(Color.FromRgb(0x2B, 0x31, 0x3E));
    static readonly Brush DawNameText = Frozen(Color.FromRgb(0xE6, 0xEA, 0xF0));
    static readonly Brush DawExtraText = Frozen(Color.FromRgb(0x98, 0xA4, 0xB8));
    static readonly Brush DawMutedText = Frozen(Color.FromRgb(0x5B, 0x64, 0x74));
    static readonly Brush DawOutline = Frozen(Color.FromRgb(0x0E, 0x10, 0x14));
    static readonly Brush DawAccent = Frozen(Color.FromRgb(0xE5, 0x9A, 0x2B));
    static readonly Brush DawRulerBg = Frozen(Color.FromRgb(0x22, 0x26, 0x2F));
    static readonly Brush DawRulerText = Frozen(Color.FromRgb(0xC8, 0xD0, 0xDC));
    static readonly Brush DawLoopFill = Frozen(Color.FromArgb(0x1C, 0x3C, 0xB8, 0x78));
    static readonly Brush DawLoopBar = Frozen(Color.FromRgb(0x3C, 0xB8, 0x78));
    static readonly Brush DawMarkerBrush = Frozen(Color.FromRgb(0xE5, 0x9A, 0x2B));
    static readonly Brush DawMuteOff = Frozen(Color.FromRgb(0x3B, 0x43, 0x52));
    static readonly Pen DawMarkerPen = FrozenPen(Color.FromRgb(0xE5, 0x9A, 0x2B), 1);
    static readonly Pen DawStepPen = FrozenPen(Color.FromRgb(0x23, 0x27, 0x30), 1);
    static readonly Pen DawBeatPen = FrozenPen(Color.FromRgb(0x2E, 0x34, 0x41), 1);
    static readonly Pen DawBarPen = FrozenPen(Color.FromRgb(0x46, 0x4F, 0x62), 1);
    static readonly Pen DawRowPen = FrozenPen(Color.FromRgb(0x26, 0x2B, 0x35), 1);
    static readonly Pen DawRulerTick = FrozenPen(Color.FromRgb(0x64, 0x6F, 0x82), 1);
    static readonly Typeface Face = new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    public DrumGrid()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
    }

    // ------------------------------------------------------------------ model

    public Song? Song { get; set; }
    public ConsoleTemplate? Console { get; set; }
    public int Channel { get; set; }
    /// <summary>The piano roll: zoom, marker and loop range are shared with it.</summary>
    public PianoRoll? Roll { get; set; }
    public List<DrumRow> Rows { get; set; } = new();
    /// <summary>Rows silenced for playback only, as (instrument id, pitch).</summary>
    public HashSet<(int, int)> MutedRows { get; set; } = new();
    public Rect View { get; set; }

    public int HoverRow { get; private set; } = -1;
    public int HoverStep { get; private set; } = -1;
    /// <summary>"ruler", "name", "mute", "cell" or "".</summary>
    public string HoverZone { get; private set; } = "";

    /// <summary>The channel's notes changed; the argument names the edit.</summary>
    public event Action<string>? Edited;
    /// <summary>A drum should be heard (row, volume).</summary>
    public event Action<DrumRow, int>? AuditionRow;
    public event Action? TransportChanged;
    public event Action? HoverChanged;
    public event Action<DrumRow>? RowMenuRequested;
    public event Action? MuteChanged;

    double StepW => Roll?.StepW ?? PianoRoll.DefaultStepW;
    Channel? Current => Song != null && Channel >= 0 && Channel < Song.Channels.Count ? Song.Channels[Channel] : null;
    public int Polyphony => Console != null && Song != null && Channel >= 0 && Channel < Console.ChannelCount(Song) ? Math.Max(1, Console.SpecOf(Song, Channel).Polyphony) : 1;

    public void Refresh()
    {
        Width = Gutter + (Song?.LengthSteps ?? 64) * StepW + 40;
        Height = RulerH + Math.Max(1, Rows.Count) * RowH + 6;
        InvalidateVisual();
    }

    public double XOf(double step) => Gutter + step * StepW;
    double YOf(int row) => RulerH + row * RowH;
    int StepAt(double x) => (int)Math.Floor((x - Gutter) / StepW);
    int RowAt(double y) => (int)Math.Floor((y - RulerH) / RowH);
    Rect Visible => View.Width > 0 && View.Height > 0 ? View : new Rect(0, 0, ActualWidth, ActualHeight);

    // ------------------------------------------------------------------ rendering

    protected override void OnRender(DrawingContext dc)
    {
        bool daw = UiTheme.IsDaw;
        var bg = daw ? DawBg : Bg;
        var altRow = daw ? DawAltRow : AltRow;
        var beatCol = daw ? DawBeatCol : BeatCol;
        var hoverRowBrush = daw ? DawHoverRow : HoverRowBrush;
        var beyondEnd = daw ? DawBeyondEnd : BeyondEnd;
        var nameBg = daw ? DawNameBg : NameBg;
        var nameHover = daw ? DawNameHover : NameHover;
        var nameText = daw ? DawNameText : NameText;
        var extraText = daw ? DawExtraText : ExtraText;
        var mutedText = daw ? DawMutedText : MutedText;
        var outline = daw ? DawOutline : Outline;
        var accentBrush = daw ? DawAccent : AccentBrush;
        var rulerBg = daw ? DawRulerBg : RulerBg;
        var rulerText = daw ? DawRulerText : RulerText;
        var loopFill = daw ? DawLoopFill : LoopFill;
        var loopBar = daw ? DawLoopBar : LoopBar;
        var markerBrush = daw ? DawMarkerBrush : MarkerBrush;
        var muteOff = daw ? DawMuteOff : MuteOff;
        var markerPen = daw ? DawMarkerPen : MarkerPen;
        var stepPen = daw ? DawStepPen : StepPen;
        var beatPen = daw ? DawBeatPen : BeatPen;
        var barPen = daw ? DawBarPen : BarPen;
        var rowPen = daw ? DawRowPen : RowPen;
        var rulerTick = daw ? DawRulerTick : RulerTick;

        var v = Visible;
        dc.DrawRectangle(bg, null, v);
        if (Song == null || Roll == null) return;
        var ch = Current;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        int len = Song.LengthSteps, spb = Math.Max(1, Song.StepsPerBeat), bar = spb * 4;
        double gridLeft = v.X + Gutter, gridTop = v.Y + RulerH, stepW = StepW;
        int s0 = Math.Max(0, (int)Math.Floor((gridLeft - Gutter) / stepW)), s1 = Math.Min(len, (int)Math.Ceiling((v.Right - Gutter) / stepW));
        double bottom = YOf(Rows.Count);
        var color = PianoRoll.ChannelColors[Channel % PianoRoll.ChannelColors.Length];
        var fill = Frozen(color);

        // rows, with every other beat tinted so the bar reads at a glance
        for (int r = 0; r < Rows.Count; r++)
        {
            var row = new Rect(gridLeft, YOf(r), Math.Max(0, v.Right - gridLeft), RowH);
            if (r % 2 == 1) dc.DrawRectangle(altRow, null, row);
            if (r == HoverRow) dc.DrawRectangle(hoverRowBrush, null, row);
        }
        if (stepW * spb >= 10)
            for (int s = s0 - s0 % spb; s < s1; s += spb)
                if (s >= 0 && s / spb % 2 == 0) dc.DrawRectangle(beatCol, null, new Rect(XOf(s), gridTop, spb * stepW, Math.Max(0, bottom - gridTop)));
        for (int s = s0; s <= s1; s++)
        {
            Pen? pen = s % bar == 0 ? barPen : s % spb == 0 ? (stepW * spb >= 8 ? beatPen : null) : stepW >= 7 ? stepPen : null;
            if (pen == null) continue;
            double x = Math.Round(XOf(s)) + 0.5;
            dc.DrawLine(pen, new Point(x, gridTop), new Point(x, bottom));
        }
        for (int r = 1; r <= Rows.Count; r++)
            dc.DrawLine(rowPen, new Point(gridLeft, YOf(r) + 0.5), new Point(v.Right, YOf(r) + 0.5));
        double endX = XOf(len);
        if (endX < v.Right) dc.DrawRectangle(beyondEnd, null, new Rect(Math.Max(gridLeft, endX), gridTop, v.Right - Math.Max(gridLeft, endX), Math.Max(0, bottom - gridTop)));
        if (Roll.HasLoop) dc.DrawRectangle(loopFill, null, new Rect(XOf(Roll.LoopFrom), gridTop, (Roll.LoopTo - Roll.LoopFrom) * stepW, Math.Max(0, bottom - gridTop)));

        // hits
        if (ch != null)
        {
            bool mono = Polyphony <= 1;
            var index = new Dictionary<(int, int), int>();
            for (int r = 0; r < Rows.Count; r++) index[(Rows[r].InstrumentId, Rows[r].Pitch)] = r;
            foreach (var n in ch.Notes)
            {
                if (n.Step < s0 - 1 || n.Step > s1) continue;
                if (!index.TryGetValue((n.Instrument ?? ch.Instrument, n.Pitch), out int r)) continue;
                double x = XOf(n.Step), y = YOf(r), w = Math.Max(3, stepW - 2), h = RowH - 5;
                var cell = new Rect(x + 1, y + 3, w, h);
                bool muted = MutedRows.Contains((Rows[r].InstrumentId, Rows[r].Pitch));
                if (daw)
                {
                    dc.DrawRoundedRectangle(outline, null, new Rect(cell.X - 1, cell.Y - 1, cell.Width + 2, cell.Height + 2), 2.5, 2.5);
                    dc.PushOpacity((muted ? 0.35 : 1) * (0.42 + 0.58 * Math.Clamp(n.Volume, 1, 15) / 15.0));
                    dc.DrawRoundedRectangle(fill, null, cell, 2, 2);
                    dc.Pop();
                    if (n.Volume >= Accent) dc.DrawRoundedRectangle(accentBrush, null, new Rect(cell.X, cell.Y, cell.Width, 3), 1, 1);
                }
                else
                {
                    dc.DrawRectangle(outline, null, new Rect(cell.X - 1, cell.Y - 1, cell.Width + 2, cell.Height + 2));
                    dc.PushOpacity((muted ? 0.35 : 1) * (0.4 + 0.6 * Math.Clamp(n.Volume, 1, 15) / 15.0));
                    dc.DrawRectangle(fill, null, cell);
                    dc.Pop();
                    if (w >= 5)
                    {
                        dc.DrawRectangle(Highlight, null, new Rect(cell.X, cell.Y, cell.Width, 2));
                        dc.DrawRectangle(Lowlight, null, new Rect(cell.X, cell.Bottom - 2, cell.Width, 2));
                    }
                    if (n.Volume >= Accent) dc.DrawRectangle(accentBrush, null, new Rect(cell.X, cell.Y, cell.Width, 3));
                }
                // on a one-voice channel this hit owns the step: mark the cells of the other rows
                if (mono && stepW >= 6)
                    for (int k = 0; k < Math.Max(1, n.Length); k++)
                        for (int o = 0; o < Rows.Count; o++)
                            if (o != r || k > 0) dc.DrawRectangle(TakenBrush, null, new Rect(XOf(n.Step + k) + stepW / 2 - 1, YOf(o) + RowH / 2 - 1, 3, 3));
            }
        }

        {
            double mx = Math.Round(XOf(Roll.Marker)) + 0.5;
            if (mx >= gridLeft) dc.DrawLine(markerPen, new Point(mx, gridTop), new Point(mx, bottom));
        }

        // ruler (stays at the top)
        dc.DrawRectangle(rulerBg, null, new Rect(v.X, v.Y, v.Width, RulerH));
        if (Roll.HasLoop) dc.DrawRectangle(loopBar, null, new Rect(XOf(Roll.LoopFrom), v.Y + RulerH - 5, (Roll.LoopTo - Roll.LoopFrom) * stepW, 4));
        int every = 1;
        while (every * bar * stepW < 34) every *= 2;
        for (int s = s0 - s0 % bar; s <= s1; s += bar)
        {
            if (s < 0) continue;
            double x = Math.Round(XOf(s)) + 0.5;
            dc.DrawLine(rulerTick, new Point(x, v.Y + (s / bar % every == 0 ? 2 : RulerH - 6)), new Point(x, v.Y + RulerH));
            if (s / bar % every != 0 || s >= len) continue;
            var ft = new FormattedText((s / bar + 1).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, rulerText, dpi);
            dc.DrawText(ft, new Point(x + 3, v.Y + 2));
        }
        {
            double mx = XOf(Roll.Marker);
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

        // row names (stay at the left)
        double gx = v.X;
        dc.DrawRectangle(nameBg, null, new Rect(gx, gridTop, Gutter, Math.Max(0, v.Bottom - gridTop)));
        for (int r = 0; r < Rows.Count; r++)
        {
            double y = YOf(r);
            var row = Rows[r];
            bool muted = MutedRows.Contains((row.InstrumentId, row.Pitch));
            if (r == HoverRow) dc.DrawRectangle(nameHover, null, new Rect(gx, y, Gutter - 2, RowH));
            dc.DrawRectangle(outline, null, new Rect(gx + 4, y + 6, 10, 10));
            dc.DrawRectangle(muted ? MuteOn : muteOff, null, new Rect(gx + 5, y + 7, 8, 8));
            var ft = new FormattedText(row.Name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, muted ? mutedText : row.Extra ? extraText : nameText, dpi)
                { MaxTextWidth = Gutter - MuteW - 8, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(ft, new Point(gx + MuteW + 2, y + (RowH - ft.Height) / 2));
            dc.DrawLine(rowPen, new Point(gx, y + RowH + 0.5), new Point(gx + Gutter, y + RowH + 0.5));
        }
        dc.DrawRectangle(outline, null, new Rect(gx + Gutter - 2, gridTop, 2, Math.Max(0, v.Bottom - gridTop)));
        dc.DrawRectangle(rulerBg, null, new Rect(gx, v.Y, Gutter - 2, RulerH - 1));
        var corner = new FormattedText("DRUM · BAR", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 10, rulerText, dpi);
        dc.DrawText(corner, new Point(gx + 6, v.Y + 3));
    }

    // ------------------------------------------------------------------ mouse

    enum Drag { None, Paint, Erase, Ruler }
    Drag _mode;
    int _paintVolume = Normal, _downStep, _lastStep = -1, _lastRow = -1;
    bool _changed, _ruleMoved;

    public bool IsDragging => _mode != Drag.None;

    bool Apply(int row, int step, int volume)
    {
        var ch = Current;
        if (ch == null || Song == null || row < 0 || row >= Rows.Count || step < 0 || step >= Song.LengthSteps) return false;
        if (!DrumGridModel.Set(ch, Rows[row], step, volume, Polyphony)) return false;
        _changed = true;
        InvalidateVisual();
        return true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        var ch = Current;
        if (ch == null || Song == null || Roll == null) return;
        var pos = e.GetPosition(this);
        var v = Visible;
        e.Handled = true;
        int step = StepAt(pos.X), row = RowAt(pos.Y);
        if (pos.Y < v.Y + RulerH)
        {
            if (pos.X < v.X + Gutter) return;
            _mode = Drag.Ruler; _downStep = Math.Clamp(step, 0, Song.LengthSteps - 1); _ruleMoved = false;
            CaptureMouse();
            return;
        }
        if (row < 0 || row >= Rows.Count) return;
        if (pos.X < v.X + Gutter)
        {
            var key = (Rows[row].InstrumentId, Rows[row].Pitch);
            if (pos.X < v.X + MuteW)
            {
                if (!MutedRows.Remove(key)) MutedRows.Add(key);
                MuteChanged?.Invoke();
                InvalidateVisual();
            }
            else AuditionRow?.Invoke(Rows[row], Normal);
            return;
        }
        if (step < 0 || step >= Song.LengthSteps) return;
        var have = DrumGridModel.Find(ch, Rows[row], step);
        var mods = Keyboard.Modifiers;
        _changed = false;
        if ((mods & ModifierKeys.Shift) != 0)
        {
            // cycle ghost -> normal -> accent on an existing hit (or write a ghost)
            int next = have == null ? Ghost : have.Volume < Normal ? Normal : have.Volume < Accent ? Accent : Ghost;
            if (Apply(row, step, next)) { AuditionRow?.Invoke(Rows[row], next); Edited?.Invoke("change drum accent"); }
            return;
        }
        if (have != null)
        {
            _mode = Drag.Erase;
            Apply(row, step, 0);
        }
        else
        {
            _mode = Drag.Paint;
            _paintVolume = (mods & ModifierKeys.Control) != 0 ? Accent : Normal;
            if (Apply(row, step, _paintVolume)) AuditionRow?.Invoke(Rows[row], _paintVolume);
        }
        _lastStep = step; _lastRow = row;
        CaptureMouse();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        var ch = Current;
        if (ch == null || Song == null || Roll == null) return;
        var pos = e.GetPosition(this);
        var v = Visible;
        e.Handled = true;
        if (pos.Y < v.Y + RulerH)
        {
            if (Roll.HasLoop) { Roll.LoopFrom = Roll.LoopTo = 0; TransportChanged?.Invoke(); InvalidateVisual(); }
            return;
        }
        int row = RowAt(pos.Y), step = StepAt(pos.X);
        if (row < 0 || row >= Rows.Count) return;
        if (pos.X < v.X + Gutter) { RowMenuRequested?.Invoke(Rows[row]); return; }
        _changed = false;
        _mode = Drag.Erase;
        Apply(row, step, 0);
        _lastStep = step; _lastRow = row;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        var v = Visible;
        int step = StepAt(pos.X), row = RowAt(pos.Y);
        if (_mode == Drag.Ruler && Song != null && Roll != null)
        {
            int s = Math.Clamp(step, 0, Song.LengthSteps);
            if (s != _downStep)
            {
                _ruleMoved = true;
                Roll.LoopFrom = Math.Min(_downStep, s);
                Roll.LoopTo = Math.Max(_downStep, s) + (s < _downStep ? 1 : 0);
                InvalidateVisual();
            }
        }
        else if (_mode is Drag.Paint or Drag.Erase)
        {
            if (step != _lastStep || row != _lastRow)
            {
                // fill the cells between the last and the current position of the row under the mouse
                int from = _lastRow == row && _lastStep >= 0 ? _lastStep : step, a = Math.Min(from, step), b = Math.Max(from, step);
                for (int s = a; s <= b; s++) Apply(row, s, _mode == Drag.Paint ? _paintVolume : 0);
                _lastStep = step; _lastRow = row;
            }
        }
        string zone = pos.Y < v.Y + RulerH ? "ruler" : row < 0 || row >= Rows.Count ? "" : pos.X < v.X + MuteW ? "mute" : pos.X < v.X + Gutter ? "name" : "cell";
        int hr = zone is "" or "ruler" ? -1 : row, hs = zone is "cell" or "ruler" ? step : -1;
        if (hr != HoverRow || hs != HoverStep || zone != HoverZone)
        {
            bool rowChanged = hr != HoverRow;
            HoverRow = hr; HoverStep = hs; HoverZone = zone;
            Cursor = zone is "name" or "mute" ? Cursors.Hand : Cursors.Arrow;
            if (rowChanged) InvalidateVisual();
            HoverChanged?.Invoke();
        }
    }

    void EndDrag()
    {
        var mode = _mode;
        _mode = Drag.None;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (mode == Drag.Ruler && Roll != null && Song != null)
        {
            if (!_ruleMoved) Roll.Marker = _downStep;
            TransportChanged?.Invoke();
            InvalidateVisual();
        }
        else if (_changed) Edited?.Invoke(mode == Drag.Paint ? "draw drum hits" : "erase drum hits");
        _changed = false;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (_mode != Drag.None) { EndDrag(); e.Handled = true; } }
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { if (_mode != Drag.None) { EndDrag(); e.Handled = true; } }
    protected override void OnLostMouseCapture(MouseEventArgs e) { if (_mode != Drag.None) EndDrag(); base.OnLostMouseCapture(e); }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (HoverRow != -1 || HoverZone != "") { HoverRow = -1; HoverStep = -1; HoverZone = ""; InvalidateVisual(); HoverChanged?.Invoke(); }
        base.OnMouseLeave(e);
    }
}
