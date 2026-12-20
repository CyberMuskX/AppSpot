using System.IO;
using System.Text.Json;

namespace AppSpot.Models;

public sealed class UsageRecord
{
    public int Count { get; set; }
    public DateTime LastUsedUtc { get; set; }
}

public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppSpot");

    public static string SettingsFilePath => Path.Combine(DataDirectory, "settings.json");

    public string HotkeyPreset { get; set; } = "Alt+Space";
    public string PositionMode { get; set; } = "Center"; // "Center" or "NearStartMenu"
    public bool AutoStartWithWindows { get; set; }
    public List<string> CustomFolders { get; set; } = [];
    public HashSet<string> PinnedIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> HiddenIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, UsageRecord> UsageStats { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.PinnedIds = new HashSet<string>(loaded.PinnedIds ?? [], StringComparer.OrdinalIgnoreCase);
                    loaded.HiddenIds = new HashSet<string>(loaded.HiddenIds ?? [], StringComparer.OrdinalIgnoreCase);
                    loaded.UsageStats = new Dictionary<string, UsageRecord>(loaded.UsageStats ?? [], StringComparer.OrdinalIgnoreCase);
                    loaded.CustomFolders ??= [];
                    if (string.IsNullOrWhiteSpace(loaded.HotkeyPreset))
                        loaded.HotkeyPreset = "Alt+Space";
                    if (loaded.PositionMode is not ("Center" or "NearStartMenu"))
                        loaded.PositionMode = "Center";
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults on corrupted settings.
        }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            var json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
        }
        catch
        {
            // Best-effort persistence.
        }
    }
}
