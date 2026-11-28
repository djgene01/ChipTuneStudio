using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App;

// Knob strip above the instrument JSON: the macro controls of a drum-machine voice (tune / decay / tone / snap / drive)
// and of a multi-oscillator analog patch (drift / noise / ring / pitch envelope). Dragging a gauge edits the
// instrument in place; ♪ TEST plays the result.
public partial class MainWindow
{
    void ShowMachinePanel()
    {
        MachinePanel.Children.Clear();
        var ins = SelectedInstrument;
        bool usable = ins != null && Console.SupportsSynthFeatures && ins.Dx == null;
        if (usable && ins!.Drum is { } d)
        {
            MachineHeader($"DRUM · {(d.Style ?? "808").ToUpperInvariant()} {(d.Type ?? "kick").ToUpperInvariant()}");
            MachineGauge("TUNE", -24, 24, d.Tune, "0", v => d.Tune = v, "Tuning in semitones", 1);
            MachineGauge("DECAY", 0, 1, d.Decay, "0.00", v => d.Decay = v, "Short .. long");
            MachineGauge("TONE", 0, 1, d.Tone, "0.00", v => d.Tone = v, "Dark .. bright");
            MachineGauge("SNAP", 0, 1, d.Snap, "0.00", v => d.Snap = v, "Kick / tom: attack punch. Snare: noise amount. Clap: tightness. Cymbals: noise mixed into the metal");
            MachineGauge("DRIVE", 0, 1, d.Drive, "0.00", v => d.Drive = v, "Saturation");
        }
        else if (usable && ins!.Analog is { } a)
        {
            int n = Math.Min(3, a.Oscillators?.Count ?? 0);
            MachineHeader($"ANALOG · {n} OSC{(a.Sync ? " · SYNC" : "")}");
            MachineGauge("DRIFT", 0, 1, a.Drift, "0.00", v => a.Drift = v, "Random detune per note and oscillator");
            MachineGauge("NOISE", 0, 1, a.NoiseLevel, "0.00", v => a.NoiseLevel = v, "White noise level");
            MachineGauge("RING", 0, 1, a.RingLevel, "0.00", v => a.RingLevel = v, "Ring modulation of oscillator 1 x oscillator 2");
            MachineGauge("P.ENV", -48, 48, a.PitchEnvAmount, "0", v => a.PitchEnvAmount = v, $"Pitch envelope depth in semitones (target: {a.PitchEnvTarget}, decay {a.PitchEnvDecayMs} ms)", 1);
        }
        else if (ins?.Sample is { } s && ins.Dx == null)
        {
            MachineHeader(string.Create(CultureInfo.InvariantCulture, $"SAMPLE · {s.Seconds:0.00} S{(s.LoopStart >= 0 ? " · LOOP" : "")}"));
            MachinePanel.Children[^1].SetValue(FrameworkElement.ToolTipProperty, $"{s.Name}: {s.Frames} frames at {s.Rate} Hz");
            MachineGauge("ROOT", 0, 127, s.RootNote, "0", v => s.RootNote = (int)v, "Note at which the recording plays at its own pitch (60 = C4)", 1);
            MachineGauge("FINE", -100, 100, s.FineTuneCents, "0", v => s.FineTuneCents = v, "Fine tuning in cents", 1);
        }
        MachinePanel.Visibility = MachinePanel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void MachineHeader(string text) =>
        MachinePanel.Children.Add(new PixelText { Text = text, Foreground = Gold, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 4) });

    void MachineGauge(string label, double min, double max, double value, string format, Action<double> set, string tip, double snap = 0)
    {
        var text = new PixelText { Text = label, Foreground = Sky, Width = 62, HorizontalAlignment = HorizontalAlignment.Left, ClipToBounds = true };
        var number = new TextBlock { Width = 40, TextAlignment = TextAlignment.Right, FontSize = 11, Foreground = Soft, VerticalAlignment = VerticalAlignment.Center };
        string Show(double v) => v.ToString(format, CultureInfo.InvariantCulture);
        var gauge = new Slider { Minimum = min, Maximum = max, Value = double.IsFinite(value) ? Math.Clamp(value, min, max) : min, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
        if (snap > 0) { gauge.TickFrequency = snap; gauge.IsSnapToTickEnabled = true; }
        number.Text = Show(gauge.Value);
        gauge.ValueChanged += (_, _) =>
        {
            if (_updating) return;
            set(Math.Round(gauge.Value, 2));
            number.Text = Show(gauge.Value);
            MarkEdited();
            ShowInstrumentJson();
        };
        var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
        DockPanel.SetDock(text, Dock.Left);
        DockPanel.SetDock(number, Dock.Right);
        row.Children.Add(text);
        row.Children.Add(number);
        row.Children.Add(gauge);
        MachinePanel.Children.Add(row);
    }
}
