using System.IO;
using System.Text.Json;
using System.Windows;

namespace ChipTuneStudio.App;

public enum UiMode { Retro, Daw }

/// <summary>
/// Switches live between the classic 16-bit NES/RPG theme (Retro) and the studio-grade DAW workspace (Daw),
/// persisting the user's choice in %LOCALAPPDATA%\ChipTuneStudio\ui-settings.json for the next launch.
/// </summary>
public static class UiTheme
{
    static readonly Uri RetroUri = new("/ChipTuneStudio;component/Themes/RetroTheme.xaml", UriKind.Relative);
    static readonly Uri DawUri = new("/ChipTuneStudio;component/Themes/DawTheme.xaml", UriKind.Relative);

    static ResourceDictionary? _activeDict;

    public static UiMode Current { get; private set; } = UiMode.Retro;
    public static bool IsDaw => Current == UiMode.Daw;

    public static event Action<UiMode>? Changed;

    public static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ChipTuneStudio", "ui-settings.json");

    sealed class UiSettings { public string? Mode { get; set; } }

    public static UiMode LoadPreference(string? path = null)
    {
        try
        {
            string file = path ?? SettingsPath;
            if (!File.Exists(file)) return UiMode.Retro;
            var s = JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(file),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return string.Equals(s?.Mode, "daw", StringComparison.OrdinalIgnoreCase) ? UiMode.Daw : UiMode.Retro;
        }
        catch { return UiMode.Retro; }
    }

    public static void SavePreference(UiMode mode, string? path = null)
    {
        try
        {
            string file = path ?? SettingsPath;
            string? dir = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(new UiSettings { Mode = mode == UiMode.Daw ? "daw" : "retro" });
            File.WriteAllText(file, json);
        }
        catch { /* non-fatal: never block switching themes if disk is read-only */ }
    }

    public static void Apply(UiMode mode, bool save = true)
    {
        Current = mode;
        if (save) SavePreference(mode);

        if (Application.Current?.Resources is { } res)
        {
            var dict = new ResourceDictionary { Source = mode == UiMode.Daw ? DawUri : RetroUri };
            if (_activeDict != null) res.MergedDictionaries.Remove(_activeDict);
            res.MergedDictionaries.Add(dict);
            _activeDict = dict;
        }

        Changed?.Invoke(mode);
    }
}
