using System.Text.Json;
using System.Text.Json.Serialization;

namespace ApoSwitcher;

public enum ThemeMode { System, Light, Dark }

/// <summary>User choices, stored as <c>settings.json</c> in the data folder.</summary>
internal sealed class AppSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Name of the active preset, or null when none is chosen.</summary>
    public string? Preset { get; set; }

    /// <summary>Master switch: when false the EQ is bypassed on every device.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Playback endpoint IDs the EQ applies to.</summary>
    public List<string> DeviceIds { get; set; } = new();

    /// <summary>Starred preset names, listed first in the preset menus.</summary>
    public List<string> Favorites { get; set; } = new();

    /// <summary>Preset names in the order the user dragged them into. Presets missing here come last.</summary>
    public List<string> PresetOrder { get; set; } = new();

    /// <summary>The last sort chosen: by date added (true) or name (false); null after dragging a preset.</summary>
    public bool? SortedByDate { get; set; } = false;

    /// <summary>Show a Windows notification when the EQ stops working.</summary>
    public bool Notifications { get; set; } = true;

    /// <summary>Keep running in the tray when the window is closed; false exits the app.</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>The key combination that switches to a preset, by preset name (a <see cref="Keys"/> value).</summary>
    public Dictionary<string, int> Shortcuts { get; set; } = new();

    /// <summary>Look for a new version once a day.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>When the last automatic check for a new version succeeded.</summary>
    public DateTime? LastUpdateCheck { get; set; }

    /// <summary>A version whose prompt the user turned off. It is still offered in the settings menu.</summary>
    public string? SkippedVersion { get; set; }

    /// <summary>Window colors: follow Windows, or always light or dark.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<ThemeMode>))]
    public ThemeMode Theme { get; set; } = ThemeMode.System;

    /// <summary>True when no settings file existed yet (first run).</summary>
    [JsonIgnore]
    public bool IsNew { get; private set; }

    /// <summary>
    /// Loads settings. A missing file gives defaults; a corrupt file is set aside as <c>.corrupt</c>
    /// (and logged) so the app still starts and the user's file is not lost.
    /// </summary>
    public static AppSettings Load(string path)
    {
        if (!File.Exists(path))
            return new AppSettings { IsNew = true };
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json)
                ?? throw new JsonException("settings.json is empty.");
            settings.DeviceIds = settings.DeviceIds.Select(id => id.ToLowerInvariant()).Distinct().ToList();
            return settings;
        }
        catch (JsonException ex)
        {
            Log.Error("settings_corrupt", ex, ("path", path));
            File.Move(path, path + ".corrupt", overwrite: true);
            return new AppSettings { IsNew = true };
        }
    }

    /// <summary>Saves atomically (temp file, then replace).</summary>
    /// <exception cref="IOException">The file could not be written.</exception>
    public void Save(string path)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, path, overwrite: true);
    }
}
