using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App;

/// <summary>
/// Read-only strip under the piano roll: the automation lanes of the selected channel (and the song-level lanes) drawn
/// as thin lines on the roll's time axis. Each lane is scaled to its own value span; the legend shows that span.
/// </summary>
public sealed class AutomationStrip : FrameworkElement
{
    static readonly Brush Bg = Frozen(Color.FromRgb(0x06, 0x06, 0x20));
    static readonly Brush GutterBg = Frozen(Color.FromRgb(0x14, 0x1E, 0x78));
    static readonly Brush Edge = Frozen(Color.FromRgb(0x98, 0xA8, 0xF8));
    static readonly Brush LegendBg = Frozen(Color.FromArgb(0xC0, 0x06, 0x06, 0x20));
    static readonly Pen BarPen = FrozenPen(Color.FromRgb(0x28, 0x30, 0x78), 1);
    static readonly Brush DawBg = Frozen(Color.FromRgb(0x12, 0x15, 0x1A));
    static readonly Brush DawGutterBg = Frozen(Color.FromRgb(0x1F, 0x23, 0x2C));
    static readonly Brush DawEdge = Frozen(Color.FromRgb(0x42, 0x4B, 0x5B));
    static readonly Brush DawLegendBg = Frozen(Color.FromArgb(0xD0, 0x12, 0x15, 0x1A));
    static readonly Pen DawBarPen = FrozenPen(Color.FromRgb(0x36, 0x3D, 0x4C), 1);
    static readonly Typeface Face = new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    static readonly Color[] LaneColors =
    {
        Color.FromRgb(0x78, 0xE0, 0xF8), Color.FromRgb(0xF8, 0xD8, 0x30), Color.FromRgb(0x7C, 0xF0, 0x9C), Color.FromRgb(0xFF, 0x8F, 0xD0),
        Color.FromRgb(0xFF, 0x9A, 0x5C), Color.FromRgb(0xC0, 0x8B, 0xFF), Color.FromRgb(0xE8, 0xE0, 0x6A), Color.FromRgb(0x4F, 0xE0, 0xD0),
    };
    static readonly Color SongColor = Color.FromRgb(0xD8, 0xE0, 0xFF);

    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static Pen FrozenPen(Color c, double t) { var p = new Pen(Frozen(c), t); p.Freeze(); return p; }

    public Song? Song { get; set; }
    public int SelectedChannel { get; set; }
    /// <summary>Horizontal scroll offset of the piano roll, so both share one time axis.</summary>
    public double Offset { get; set; }
    /// <summary>Width of one step (the piano roll's horizontal zoom).</summary>
    public double StepW { get; set; } = PianoRoll.DefaultStepW;

    /// <summary>The lanes this strip would draw for a song / channel (channel lanes first, then song lanes).</summary>
    public static List<(string label, AutomationLane lane, bool song)> LanesOf(Song? song, int channel)
    {
        var res = new List<(string, AutomationLane, bool)>();
        if (song == null) return res;
        if (channel >= 0 && channel < song.Channels.Count && song.Channels[channel].Automation is { } cl)
            foreach (var l in cl)
                if (l?.Points is { Count: > 0 }) res.Add((l.Param, l, false));
        if (song.Automation is { } sl)
            foreach (var l in sl)
                if (l?.Points is { Count: > 0 }) res.Add((l.Param, l, true));
        return res;
    }

    static string Num(double v) => Math.Abs(v) >= 100 ? v.ToString("0", CultureInfo.InvariantCulture) : v.ToString("0.##", CultureInfo.InvariantCulture);

    protected override void OnRender(DrawingContext dc)
    {
        bool daw = UiTheme.IsDaw;
        var bg = daw ? DawBg : Bg;
        var gutterBg = daw ? DawGutterBg : GutterBg;
        var edge = daw ? DawEdge : Edge;
        var legendBg = daw ? DawLegendBg : LegendBg;
        var barPen = daw ? DawBarPen : BarPen;

        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));
        if (Song == null || w <= 0 || h <= 0) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));

        double x0 = PianoRoll.Gutter - Offset;
        int first = Math.Max(0, (int)Math.Floor(-x0 / StepW)), last = Math.Min(Song.LengthSteps, (int)Math.Ceiling((w - x0) / StepW));
        int bar = Math.Max(1, Song.StepsPerBeat) * 4;
        for (int s = first - first % bar; s <= last; s += bar)
        {
            double x = Math.Round(x0 + s * StepW) + 0.5;
            dc.DrawLine(barPen, new Point(x, 0), new Point(x, h));
        }

        var lanes = LanesOf(Song, SelectedChannel);
        const double top = 14, bottom = 4;
        double legendX = PianoRoll.Gutter + 5;
        var legends = new List<(FormattedText text, double x)>();
        for (int i = 0; i < lanes.Count; i++)
        {
            var (label, lane, isSong) = lanes[i];
            var color = isSong ? SongColor : LaneColors[i % LaneColors.Length];
            double min = lane.Points.Min(p => p.Value), max = lane.Points.Max(p => p.Value), span = max - min;
            var pen = new Pen(Frozen(color), isSong ? 1 : 2);
            if (isSong) pen.DashStyle = new DashStyle(new double[] { 4, 3 }, 0);
            pen.Freeze();

            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                bool started = false;
                for (double s = first; s <= last; s += 0.5)
                {
                    double v = lane.ValueAt(s) ?? min;
                    double norm = span > 0 ? (v - min) / span : 0.5;
                    var pt = new Point(x0 + s * StepW, h - bottom - norm * (h - top - bottom));
                    if (!started) { ctx.BeginFigure(pt, false, false); started = true; }
                    else ctx.LineTo(pt, true, true);
                }
            }
            g.Freeze();
            dc.DrawGeometry(null, pen, g);

            string range = span > 0 ? $"{Num(min)}..{Num(max)}" : Num(min);
            var ft = new FormattedText($"{(isSong ? "SONG " : "")}{label.ToUpperInvariant()} {range}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 10, Frozen(color), dpi);
            legends.Add((ft, legendX));
            legendX += ft.Width + 12;
        }

        // legend (does not scroll) and the gutter cell
        if (legends.Count > 0) dc.DrawRectangle(legendBg, null, new Rect(PianoRoll.Gutter, 0, Math.Min(w - PianoRoll.Gutter, legendX - PianoRoll.Gutter), 13));
        foreach (var (text, x) in legends) dc.DrawText(text, new Point(x, 1));
        dc.DrawRectangle(gutterBg, null, new Rect(0, 0, PianoRoll.Gutter - 2, h));
        var auto = new FormattedText("AUTO", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, edge, dpi);
        dc.DrawText(auto, new Point((PianoRoll.Gutter - 2 - auto.Width) / 2, (h - auto.Height) / 2));
        dc.DrawRectangle(edge, null, new Rect(0, 0, w, 1));
        dc.Pop();
    }
}
