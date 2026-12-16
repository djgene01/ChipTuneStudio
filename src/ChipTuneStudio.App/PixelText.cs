using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace ChipTuneStudio.App;

/// <summary>Text drawn with a built-in 5x7 bitmap font and a hard drop shadow, like 16-bit console menus. Upper case only.</summary>
public sealed class PixelText : FrameworkElement
{
    static readonly Dictionary<char, byte[]> Glyphs = new()
    {
        ['A'] = new byte[] { 0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 }, ['B'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E },
        ['C'] = new byte[] { 0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E }, ['D'] = new byte[] { 0x1E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x1E },
        ['E'] = new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F }, ['F'] = new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10 },
        ['G'] = new byte[] { 0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F }, ['H'] = new byte[] { 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 },
        ['I'] = new byte[] { 0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E }, ['J'] = new byte[] { 0x07, 0x02, 0x02, 0x02, 0x02, 0x12, 0x0C },
        ['K'] = new byte[] { 0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11 }, ['L'] = new byte[] { 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F },
        ['M'] = new byte[] { 0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11 }, ['N'] = new byte[] { 0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11 },
        ['O'] = new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E }, ['P'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10 },
        ['Q'] = new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D }, ['R'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11 },
        ['S'] = new byte[] { 0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E }, ['T'] = new byte[] { 0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04 },
        ['U'] = new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E }, ['V'] = new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04 },
        ['W'] = new byte[] { 0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11 }, ['X'] = new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11 },
        ['Y'] = new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04 }, ['Z'] = new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F },
        ['0'] = new byte[] { 0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E }, ['1'] = new byte[] { 0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E },
        ['2'] = new byte[] { 0x0E, 0x11, 0x01, 0x02, 0x04, 0x08, 0x1F }, ['3'] = new byte[] { 0x1F, 0x02, 0x04, 0x02, 0x01, 0x11, 0x0E },
        ['4'] = new byte[] { 0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02 }, ['5'] = new byte[] { 0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E },
        ['6'] = new byte[] { 0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E }, ['7'] = new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08 },
        ['8'] = new byte[] { 0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E }, ['9'] = new byte[] { 0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C },
        ['.'] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C }, [','] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x0C, 0x04, 0x08 },
        [':'] = new byte[] { 0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00 }, ['-'] = new byte[] { 0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00 },
        ['+'] = new byte[] { 0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00 }, ['/'] = new byte[] { 0x00, 0x01, 0x02, 0x04, 0x08, 0x10, 0x00 },
        ['('] = new byte[] { 0x02, 0x04, 0x08, 0x08, 0x08, 0x04, 0x02 }, [')'] = new byte[] { 0x08, 0x04, 0x02, 0x02, 0x02, 0x04, 0x08 },
        ['%'] = new byte[] { 0x18, 0x19, 0x02, 0x04, 0x08, 0x13, 0x03 }, ['!'] = new byte[] { 0x04, 0x04, 0x04, 0x04, 0x04, 0x00, 0x04 },
        ['?'] = new byte[] { 0x0E, 0x11, 0x01, 0x02, 0x04, 0x00, 0x04 }, ['*'] = new byte[] { 0x00, 0x04, 0x15, 0x0E, 0x15, 0x04, 0x00 },
        ['\''] = new byte[] { 0x0C, 0x04, 0x08, 0x00, 0x00, 0x00, 0x00 }, ['#'] = new byte[] { 0x0A, 0x0A, 0x1F, 0x0A, 0x1F, 0x0A, 0x0A },
        ['='] = new byte[] { 0x00, 0x00, 0x1F, 0x00, 0x1F, 0x00, 0x00 }, ['&'] = new byte[] { 0x0C, 0x12, 0x14, 0x08, 0x15, 0x12, 0x0D },
        ['>'] = new byte[] { 0x08, 0x04, 0x02, 0x01, 0x02, 0x04, 0x08 }, ['<'] = new byte[] { 0x02, 0x04, 0x08, 0x10, 0x08, 0x04, 0x02 },
        ['_'] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x1F }, ['·'] = new byte[] { 0x00, 0x00, 0x00, 0x0C, 0x0C, 0x00, 0x00 },
        ['…'] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x15, 0x15 }, ['▶'] = new byte[] { 0x10, 0x18, 0x1C, 0x1E, 0x1C, 0x18, 0x10 }, ['◀'] = new byte[] { 0x01, 0x03, 0x07, 0x0F, 0x07, 0x03, 0x01 }, ['▾'] = new byte[] { 0x00, 0x00, 0x1F, 0x0E, 0x04, 0x00, 0x00 },
        ['■'] = new byte[] { 0x00, 0x1F, 0x1F, 0x1F, 0x1F, 0x1F, 0x00 }, ['♪'] = new byte[] { 0x04, 0x06, 0x05, 0x05, 0x0C, 0x1C, 0x08 },
        ['★'] = new byte[] { 0x04, 0x04, 0x1F, 0x0E, 0x0E, 0x1B, 0x11 }, ['♥'] = new byte[] { 0x00, 0x0A, 0x1F, 0x1F, 0x0E, 0x04, 0x00 },
    };

    static readonly Brush ShadowBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x08, 0x08, 0x20)));
    static readonly Typeface DawFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static readonly Typeface DawTitleFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(PixelText),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((PixelText)d)._geometry = null));
    public static readonly DependencyProperty PixelSizeProperty = DependencyProperty.Register(nameof(PixelSize), typeof(double), typeof(PixelText),
        new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits, (d, _) => ((PixelText)d)._geometry = null));
    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(nameof(Foreground), typeof(Brush), typeof(PixelText),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ShadowProperty = DependencyProperty.Register(nameof(Shadow), typeof(bool), typeof(PixelText),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double PixelSize { get => (double)GetValue(PixelSizeProperty); set => SetValue(PixelSizeProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public bool Shadow { get => (bool)GetValue(ShadowProperty); set => SetValue(ShadowProperty, value); }

    Geometry? _geometry;
    FormattedText? _dawText;

    public bool UsePixelFont { get; set; }

    public PixelText()
    {
        SnapsToDevicePixels = true;
        VerticalAlignment = VerticalAlignment.Center;
        RenderOptions.SetEdgeMode(this, UiTheme.IsDaw ? EdgeMode.Unspecified : EdgeMode.Aliased);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    void OnLoaded(object sender, RoutedEventArgs e) => UiTheme.Changed += OnThemeChanged;
    void OnUnloaded(object sender, RoutedEventArgs e) => UiTheme.Changed -= OnThemeChanged;

    void OnThemeChanged(UiMode _)
    {
        _dawText = null;
        RenderOptions.SetEdgeMode(this, UiTheme.IsDaw ? EdgeMode.Unspecified : EdgeMode.Aliased);
        InvalidateMeasure();
        InvalidateVisual();
    }

    FormattedText BuildDawText()
    {
        string raw = Text ?? "";
        double px = PixelSize;
        double em = px >= 3.5 ? 17.0 : px >= 2.5 ? 14.0 : UiTheme.IsDaw ? 12 : 13;
        var face = px >= 3.0 ? DawTitleFace : DawFace;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        return new FormattedText(raw, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, em, Foreground ?? Brushes.White, dpi);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (UiTheme.IsDaw || !UsePixelFont)
        {
            if (string.IsNullOrEmpty(Text)) return new Size(0, 0);
            var ft = BuildDawText();
            return new Size(Math.Ceiling(ft.Width), Math.Ceiling(ft.Height));
        }
        double px = PixelSize;
        int n = (Text ?? "").Length;
        double extra = Shadow ? px : 0;
        return new Size(n == 0 ? 0 : n * 6 * px - px + extra, 7 * px + extra);
    }

    Geometry Build()
    {
        double px = PixelSize;
        var g = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var ctx = g.Open())
        {
            string text = (Text ?? "").ToUpperInvariant();
            for (int i = 0; i < text.Length; i++)
            {
                if (!Glyphs.TryGetValue(text[i], out var rows)) continue;
                double x0 = i * 6 * px;
                for (int r = 0; r < 7; r++)
                    for (int c = 0; c < 5; c++)
                    {
                        if ((rows[r] & (0x10 >> c)) == 0) continue;
                        int run = 1;                                    // merge horizontal runs into one rectangle
                        while (c + run < 5 && (rows[r] & (0x10 >> (c + run))) != 0) run++;
                        double x = x0 + c * px, y = r * px;
                        ctx.BeginFigure(new Point(x, y), true, true);
                        ctx.LineTo(new Point(x + run * px, y), false, false);
                        ctx.LineTo(new Point(x + run * px, y + px), false, false);
                        ctx.LineTo(new Point(x, y + px), false, false);
                        c += run - 1;
                    }
            }
        }
        g.Freeze();
        return g;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (UiTheme.IsDaw || !UsePixelFont)
        {
            if (string.IsNullOrEmpty(Text)) return;
            _dawText = BuildDawText();
            dc.DrawText(_dawText, new Point(0, 0));
            return;
        }
        _geometry ??= Build();
        if (Shadow)
        {
            dc.PushTransform(new TranslateTransform(PixelSize, PixelSize));
            dc.DrawGeometry(ShadowBrush, null, _geometry);
            dc.Pop();
        }
        dc.DrawGeometry(Foreground, null, _geometry);
    }
}
