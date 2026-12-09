using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace ChipTuneStudio.App;

// Studio DAW vs NES Retro workspace switching, live LCD transport counter, compact DAW MCP menu, and Scale Lock toggle.
public partial class MainWindow
{
    static readonly FontFamily RetroFont = new("Consolas");
    static readonly FontFamily DawFont = new("Segoe UI");

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    void UpdateTitleBarTheme(bool dark)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int val = dark ? 1 : 0;
            // DWMWA_USE_IMMERSIVE_DARK_MODE = 20 (Windows 10 2004+ / Windows 11)
            DwmSetWindowAttribute(hwnd, 20, ref val, sizeof(int));
        }
        catch { /* older Windows versions ignore safely */ }
    }

    bool _mcpOk;
    string? _mcpError;
    bool _mcpStdio;

    void InitTheme()
    {
        UiTheme.Changed += OnThemeChanged;
        Closed += (_, _) => UiTheme.Changed -= OnThemeChanged;
        SourceInitialized += (_, _) => UpdateTitleBarTheme(UiTheme.IsDaw);
        ApplyWindowTheme(UiTheme.Current);
        UpdateScaleLockUi();
        UpdateLcd();
    }

    void OnThemeChanged(UiMode mode) => ApplyWindowTheme(mode);

    void ApplyWindowTheme(UiMode mode)
    {
        bool daw = mode == UiMode.Daw;

        FontFamily = daw ? DawFont : RetroFont;
        FontSize = daw ? 12.5 : 13;
        TextOptions.SetTextRenderingMode(this, daw ? TextRenderingMode.ClearType : TextRenderingMode.Aliased);

        RetroHeader.Visibility = daw ? Visibility.Collapsed : Visibility.Visible;
        DawHeader.Visibility = daw ? Visibility.Visible : Visibility.Collapsed;
        BottomBar.Visibility = daw ? Visibility.Collapsed : Visibility.Visible;

        if (GuidePanel != null)
            GuidePanel.Background = new SolidColorBrush(daw ? Color.FromArgb(0xE8, 0x18, 0x1B, 0x22) : Color.FromArgb(0xD0, 0x08, 0x08, 0x30));

        if (RollScroll != null)
            RollScroll.Background = new SolidColorBrush(daw ? Color.FromRgb(0x13, 0x16, 0x1B) : Color.FromRgb(0x06, 0x06, 0x20));

        UpdateTitleBarTheme(daw);

        if (Song != null)
        {
            HighlightChannel();
            Roll.InvalidateVisual();
            Drums.InvalidateVisual();
            VelLane.InvalidateVisual();
            AutoStrip.InvalidateVisual();
            UpdateLcd();
        }
    }

    void UpdateLcd(double? liveStep = null)
    {
        if (LcdPos == null || Song == null) return;
        double step = Math.Max(0, liveStep ?? Roll.Marker);
        int spb = Math.Max(1, Song.StepsPerBeat);
        int stepsPerBar = spb * 4;
        int whole = (int)Math.Floor(step);
        int bar = whole / stepsPerBar + 1;
        int beat = (whole % stepsPerBar) / spb + 1;
        int sub = whole % spb + 1;

        LcdPos.Text = string.Create(CultureInfo.InvariantCulture, $"BAR {bar:00} : {beat} : {sub:00}");

        double secPerStep = Song.Bpm > 0 ? 60.0 / Song.Bpm / spb : 0;
        double curSec = step * secPerStep;
        double totSec = Song.LengthSteps * secPerStep;
        static string Fmt(double s) => string.Create(CultureInfo.InvariantCulture, $"{(int)(s / 60):00}:{s % 60:00.0}");
        LcdTime.Text = $"{Fmt(curSec)} / {Fmt(totSec)}";
        LcdMeta.Text = string.Create(CultureInfo.InvariantCulture, $"{Song.Bpm:0.#} BPM · {Song.Channels.Count} CH");
        DawSongTitle.Text = Song.Name + (_dirty ? " *" : "");
        DawConsoleTitle.Text = Console.Name;
    }

    void UpdateDawMcpPill()
    {
        if (DawMcpButton == null) return;
        DawMcpButton.Foreground = _mcpOk ? new SolidColorBrush(Color.FromRgb(0x3C, 0xB8, 0x78)) : new SolidColorBrush(Color.FromRgb(0xD6, 0x45, 0x45));
        DawMcpButton.ToolTip = _mcpOk
            ? $"MCP server active on localhost:{_port} — click to copy Claude Code / Desktop setup"
            : $"MCP server error on port {_port}: {_mcpError}";
    }

    void DawMode_Click(object sender, RoutedEventArgs e)
    {
        UiTheme.Apply(UiMode.Daw, save: true);
        ShowStatus("STUDIO DAW MODE (REMEMBERED FOR NEXT LAUNCH)");
    }

    void RetroMode_Click(object sender, RoutedEventArgs e)
    {
        UiTheme.Apply(UiMode.Retro, save: true);
        ShowStatus("NES RETRO MODE (REMEMBERED FOR NEXT LAUNCH)");
    }

    void DawMcp_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = DawMcpButton };
        var status = new MenuItem
        {
            Header = _mcpOk
                ? $"MCP running at http://localhost:{_port}/mcp" + (_mcpStdio ? " (+ stdio)" : "")
                : $"MCP HTTP error on port {_port}",
            IsEnabled = false,
        };
        var copyCode = new MenuItem { Header = "Copy Claude Code command" };
        copyCode.Click += CopyClaudeCode_Click;
        var copyDesk = new MenuItem { Header = "Copy Claude Desktop config" };
        copyDesk.Click += CopyClaudeDesktop_Click;
        menu.Items.Add(status);
        menu.Items.Add(new Separator());
        menu.Items.Add(copyCode);
        menu.Items.Add(copyDesk);
        menu.IsOpen = true;
    }

    void ScaleLock_Click(object sender, RoutedEventArgs e)
    {
        if (Roll.ScaleMask == null) return;
        Roll.ScaleLock = !Roll.ScaleLock;
        UpdateScaleLockUi();
        ShowStatus(Roll.ScaleLock ? "SCALE LOCK ON · NOTES SNAP TO KEY" : "SCALE LOCK OFF");
    }

    void UpdateScaleLockUi()
    {
        if (ScaleLockButton == null || Roll == null) return;
        bool hasScale = Roll.ScaleMask != null;
        if (!hasScale) Roll.ScaleLock = false;
        ScaleLockButton.IsEnabled = hasScale;
        bool on = hasScale && Roll.ScaleLock;
        ScaleLockButton.Foreground = on ? Gold : Brushes.White;
        ScaleLockButton.Opacity = on ? 1 : 0.72;
    }
}
