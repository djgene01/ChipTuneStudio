using System.IO;
using System.Windows;
using ChipTuneStudio.App.Mcp;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App;

// Opening .mml (Music Macro Language) files directly from the OPEN dialog.
public partial class MainWindow
{
    static bool IsMmlPath(string path) => path.EndsWith(".mml", StringComparison.OrdinalIgnoreCase);

    void OpenMml(string path)
    {
        var (song, report, repairs) = StudioTools.LoadMmlFile(path, new MmlImportOptions());
        if (report.NotesImported == 0)
            throw new InvalidDataException("No notes were found in this MML file." + (report.Warnings.Count > 0 ? "\n\n- " + string.Join("\n- ", report.Warnings) : ""));
        LoadSong(song, null, dirty: true);
        bool warn = report.Warnings.Count > 0 || repairs.Count > 0;
        ShowStatus($"MML OPENED · {report.NotesImported} NOTES ({report.Console.ToUpperInvariant()})", warn);
        if (!warn) return;
        MessageBox.Show(this,
            $"Opened MML for {Console.Name} ({report.NotesImported} notes, {report.Bpm:0.#} bpm):\n\n- " +
            string.Join("\n- ", report.Warnings.Concat(repairs).Take(12)),
            "ChipTune Studio", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
