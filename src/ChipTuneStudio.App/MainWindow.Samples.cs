using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using ChipTuneStudio.App.Mcp;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;
using Microsoft.Win32;

namespace ChipTuneStudio.App;

// IMPORT button of the instrument panel: DX7 SysEx (.syx), a WAV sample (.wav) or SoundFont presets (.sf2).
public partial class MainWindow
{
    void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import instruments",
            Filter = "Sounds (*.wav;*.sf2;*.syx)|*.wav;*.wave;*.sf2;*.syx|WAV sample (*.wav)|*.wav;*.wave|SoundFont 2 (*.sf2)|*.sf2|DX7 SysEx (*.syx)|*.syx|All files (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;
        string ext = Path.GetExtension(dlg.FileName).ToLowerInvariant();
        if (ext == ".syx") ImportDx7File(dlg.FileName);
        else if (ext == ".sf2") Try(() => ImportSoundFontFile(dlg.FileName));
        else if (ext == ".sf3") Try(() => throw new InvalidDataException("Compressed .sf3 SoundFonts cannot be read. Use an .sf2 file."));
        else Try(() => ImportWavFile(dlg.FileName));
    }

    string SampleKindForConsole() => Console.Channels.FirstOrDefault(c => SampleData.KindPlays(c.Kind))?.Kind ?? "synth";

    string FreeInstrumentName(string baseName)
    {
        baseName = baseName.Trim();
        if (baseName.Length == 0) baseName = "Sample";
        string name = baseName;
        for (int k = 2; Song.FindInstrument(name) != null; k++) name = $"{baseName} {k}";
        return name;
    }

    void FinishSampleImport(List<Instrument> added, string status, List<string> notes)
    {
        if (ProjectIO.FindProblem(Song) is { } problem && problem.Contains("sample frames"))
        {
            foreach (var ins in added) Song.Instruments.Remove(ins);
            throw new InvalidDataException("Not imported: " + problem);
        }
        _family = "ALL";
        _selectedInstrumentId = added[0].Id;
        SongEdited();
        bool silent = !Console.Channels.Any(c => SampleData.KindPlays(c.Kind));
        if (silent) notes.Insert(0, $"{Console.Name} has no sample channel - sample instruments are silent on this console");
        ShowStatus(status, silent);
        StatusText.ToolTip = notes.Count > 0 ? string.Join("\n", notes) : null;
    }

    void ImportWavFile(string file)
    {
        var info = new FileInfo(file);
        if (info.Length > StudioTools.MaxWavBytes) throw new InvalidDataException($"This file is too large ({info.Length / (1024 * 1024)} MB). A sample can be about 24 seconds long.");
        var notes = new List<string>();
        var sample = WavReader.Import(File.ReadAllBytes(file), info.Name, null, notes);
        var ins = new Instrument
        {
            Id = Song.Instruments.Count == 0 ? 1 : Song.Instruments.Max(i => i.Id) + 1,
            Name = FreeInstrumentName(Path.GetFileNameWithoutExtension(file)), For = SampleKindForConsole(),
            Sample = sample, ReleaseMs = sample.LoopStart >= 0 ? 120 : 300,
        };
        SongValidator.RepairInstrument(ins);
        Song.Instruments.Add(ins);
        FinishSampleImport(new List<Instrument> { ins }, $"IMPORTED SAMPLE {ins.Name.ToUpperInvariant()} · {sample.Seconds:0.00} S", notes);
    }

    void ImportSoundFontFile(string file)
    {
        var info = new FileInfo(file);
        if (info.Length > StudioTools.MaxSoundFontBytes) throw new InvalidDataException($"This SoundFont is too large to load ({info.Length / (1024 * 1024)} MB).");
        var sf = SoundFont.Load(file);
        var picked = PickPresets(sf, info.Name);
        if (picked.Count == 0) return;
        var notes = new List<string>();
        var added = new List<Instrument>();
        int nextId = Song.Instruments.Count == 0 ? 1 : Song.Instruments.Max(i => i.Id) + 1;
        string kind = SampleKindForConsole();
        foreach (var p in picked)
        {
            List<Instrument> made;
            try { made = sf.Import(p, kind, 60, 64, notes); }
            catch (InvalidDataException ex) { notes.Add($"{p.Name}: {ex.Message}"); continue; }
            foreach (var ins in made)
            {
                ins.Id = nextId++;
                ins.Name = FreeInstrumentName(ins.Name);
                SongValidator.RepairInstrument(ins);
                Song.Instruments.Add(ins);
                added.Add(ins);
            }
        }
        if (added.Count == 0) throw new InvalidDataException("Nothing could be imported.\n\n" + string.Join("\n", notes.Take(8)));
        FinishSampleImport(added, $"IMPORTED {added.Count} SOUNDFONT INSTRUMENT{(added.Count == 1 ? "" : "S")}", notes);
    }

    /// <summary>Modal list of the SoundFont's presets (multi-select). Empty result = cancelled.</summary>
    List<SfPreset> PickPresets(SoundFont sf, string fileName)
    {
        var list = new ListBox { SelectionMode = SelectionMode.Extended, Margin = new Thickness(10, 0, 10, 0), FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 13 };
        foreach (var p in sf.Presets)
            list.Items.Add(new ListBoxItem { Content = $"{p.Bank,3}:{p.Program,-3}  {p.Name}{(p.IsDrumKit ? "   [drum kit: one instrument per key]" : "")}", Tag = p });
        if (sf.Presets.Count == 1) list.SelectAll();
        var ok = new Button { Content = "Import", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 4, 10, 4) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, Padding = new Thickness(10, 4, 10, 4) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10) };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        var head = new TextBlock
        {
            Margin = new Thickness(10), TextWrapping = TextWrapping.Wrap,
            Text = $"{(sf.Name.Length > 0 ? sf.Name : fileName)} - {sf.Presets.Count} presets. Select the presets to import (Ctrl / Shift for several).\n" +
                   "A melodic preset becomes one instrument using its sample around middle C; a drum kit becomes one drum instrument per key.",
        };
        var panel = new DockPanel();
        DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(head); panel.Children.Add(buttons); panel.Children.Add(list);
        var win = new Window
        {
            Title = "Import SoundFont presets", Owner = this, Width = 520, Height = 560, MinWidth = 380, MinHeight = 300,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel, ShowInTaskbar = false,
        };
        ok.Click += (_, _) => { if (list.SelectedItems.Count > 0) win.DialogResult = true; };
        list.MouseDoubleClick += (_, _) => { if (list.SelectedItems.Count > 0) win.DialogResult = true; };
        if (win.ShowDialog() != true) return new List<SfPreset>();
        return list.SelectedItems.Cast<ListBoxItem>().Select(i => (SfPreset)i.Tag).OrderBy(p => p.Bank).ThenBy(p => p.Program).ToList();
    }

    /// <summary>Instrument JSON for the editor: the sample audio is shown as "&lt;N bytes&gt;".</summary>
    static string InstrumentEditorJson(Instrument i)
    {
        if (i.Sample == null) return JsonSerializer.Serialize(i, ProjectIO.Options);
        var node = JsonSerializer.SerializeToNode(i, ProjectIO.Options)!.AsObject();
        if (node["sample"] is JsonObject so) so["data"] = SampleData.Placeholder(i.Sample.Data);
        return node.ToJsonString(ProjectIO.Options);
    }

    /// <summary>APPLY of the JSON editor: an unchanged "&lt;N bytes&gt;" placeholder keeps the stored audio.</summary>
    static void KeepSampleData(Instrument edited, Instrument old)
    {
        if (edited.Sample is not { } s) return;
        s.Data ??= "";
        if (!SampleData.IsPlaceholder(s.Data)) return;
        if (old.Sample == null) throw new InvalidDataException("sample.data is only a placeholder - import a WAV file to give this instrument a sample");
        s.Data = old.Sample.Data;
    }
}
